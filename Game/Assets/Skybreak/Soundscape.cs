using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace Skybreak
{
    public sealed class Soundscape : MonoBehaviour
    {
        const int Rate = 24000;
        static readonly string[] Ids = {
            "click", "reload", "hit", "head", "kill", "down",
            "spawn", "victory", "hurt", "switch", "empty", "jump"
        };

        readonly AudioClip[,] shots = new AudioClip[2, 3];
        readonly AudioClip[] steps = new AudioClip[4];
        readonly Dictionary<string, AudioClip> cues = new Dictionary<string, AudioClip>();
        readonly List<AudioClip> owned = new List<AudioClip>(24);
        AudioSource[] local, world, feedback;
        AudioSource air, score;
        GameObject rack;
        Task<float[][]> beds;
        bool menu;
        uint variation = 7109;
        int foot, rifle, scatter;
        double lastBlast = -1, lastContact = -1;

        public void Init()
        {
            if (rack != null) return;
            rack = new GameObject("Relay 09 Audio");
            rack.transform.SetParent(transform, false);
            rack.SetActive(isActiveAndEnabled);
            air = Source("Ridge wind", false, 140);
            score = Source("Relay theme", false, 100);
            local = Pool("Player", 10, false, 42);
            world = Pool("Field", 12, true, 110);
            feedback = Pool("Feedback", 8, false, 32);

            // Long stereo renders run off the main thread. Only upload touches Unity.
            beds = Task.Run(() => new[] { Synth.Wind(), Synth.Theme() });
            for (int w = 0; w < 2; w++)
                for (int v = 0; v < 3; v++)
                    shots[w, v] = Upload(w == 0 ? "Rifle" : "Scatter", Synth.Gun(w == 1, v));
            for (int v = 0; v < steps.Length; v++)
                steps[v] = Upload("Deck", Synth.Boot(v));
            foreach (string id in Ids)
                cues.Add(id, Upload(id, Synth.Signal(id)));
        }

        AudioSource Source(string label, bool positional, int priority)
        {
            var node = new GameObject(label);
            node.transform.SetParent(rack.transform, false);
            var s = node.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.priority = priority;
            s.spatialBlend = positional ? 1f : 0f;
            s.dopplerLevel = 0f;
            s.reverbZoneMix = 0f;
            if (positional)
            {
                s.rolloffMode = AudioRolloffMode.Logarithmic;
                s.minDistance = 4f;
                s.maxDistance = 65f;
                s.spread = 22f;
            }
            return s;
        }

        AudioSource[] Pool(string label, int count, bool positional, int priority)
        {
            var pool = new AudioSource[count];
            for (int i = 0; i < count; i++) pool[i] = Source(label, positional, priority);
            return pool;
        }

        AudioClip Upload(string label, float[] data, int channels = 1)
        {
            var clip = AudioClip.Create(label, data.Length / channels, channels, Rate, false);
            clip.SetData(data, 0);
            owned.Add(clip);
            return clip;
        }

        public void Menu(bool on) => menu = on;

        void Update()
        {
            if (rack == null) return;
            if (beds != null && beds.IsCompleted)
            {
                var done = beds;
                beds = null;
                if (done.IsFaulted) Debug.LogException(done.Exception, this);
                else
                {
                    air.clip = Upload("Across the array", done.Result[0], 2);
                    score.clip = Upload("Daylink", done.Result[1], 2);
                    air.loop = score.loop = true;
                    air.volume = score.volume = 0f;
                }
            }
            if (air.clip == null) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
            if (!air.isPlaying) air.Play();
            air.volume = Mathf.MoveTowards(air.volume, menu ? .038f : .068f, dt * .065f);
            if (menu && !score.isPlaying) score.Play();
            score.volume = Mathf.MoveTowards(score.volume, menu ? .225f : 0f, dt * (menu ? .23f : .55f));
            if (!menu && score.isPlaying && score.volume <= 0f) score.Stop();
        }

        void Play(AudioSource[] pool, AudioClip clip, Vector3 pos, float volume, float pitchRange)
        {
            // Leave active tails intact. Reduce the gain of dense bursts before playback.
            int busy = 0;
            AudioSource free = null;
            foreach (var source in pool)
            {
                if (source.isPlaying) busy++;
                else if (free == null) free = source;
            }
            if (free == null) return;
            if (pool == world) free.transform.position = pos;
            variation = unchecked(variation * 1664525u + 1013904223u);
            free.pitch = 1f + ((variation >> 16) / 32768f - 1f) * pitchRange;
            free.volume = volume / (1f + busy * (pool == world ? .19f : .075f));
            free.clip = clip;
            free.Play();
        }

        public void Shot(Vector3 pos, int weapon, bool mine)
        {
            if (rack == null || !isActiveAndEnabled) return;
            bool heavy = weapon == 1;
            int take = heavy ? scatter++ % 3 : rifle++ % 3;
            double now = AudioSettings.dspTime;
            float gain = mine ? (heavy ? .54f : .46f) : (heavy ? .25f : .2f);
            if (now - lastBlast < .034) gain *= mine ? .83f : .46f;
            lastBlast = now;
            Play(mine ? local : world, shots[heavy ? 1 : 0, take], pos, gain, .037f);
        }

        public void Step(Vector3 pos, bool mine)
        {
            if (rack == null || !isActiveAndEnabled) return;
            Play(mine ? local : world, steps[foot++ & 3], pos, mine ? .123f : .15f, .085f);
        }

        public void Cue(string id)
        {
            if (rack == null || !isActiveAndEnabled || id == null || !cues.TryGetValue(id, out var clip)) return;
            float gain = .16f;
            switch (id)
            {
                case "hit": case "head":
                    double now = AudioSettings.dspTime;
                    if (id == "hit" && now - lastContact < .035) return;
                    lastContact = now;
                    gain = id == "head" ? .235f : .19f;
                    break;
                case "click": case "empty": gain = .105f; break;
                case "victory": case "down": case "spawn": gain = .255f; break;
                case "hurt": gain = .21f; break;
            }
            Play(feedback, clip, Vector3.zero, gain, 0f);
        }

        void OnDisable()
        {
            if (rack != null) rack.SetActive(false);
        }

        void OnEnable()
        {
            if (rack == null) return;
            air.volume = score.volume = 0f;
            rack.SetActive(true);
        }

        void OnDestroy()
        {
            if (rack != null) Destroy(rack);
            foreach (var clip in owned) Destroy(clip);
            owned.Clear();
        }

        // A render buffer in seconds. Stereo events wrap to the start of the bar
        // so even the last note's release and reflections survive the loop point.
        sealed class Synth
        {
            readonly float[] samples;
            readonly int channels;
            uint seed;

            Synth(double duration, uint seed, bool stereo = false)
            {
                this.seed = seed;
                channels = stereo ? 2 : 1;
                samples = new float[(int)Math.Round(duration * Rate) * channels];
            }

            float RandomSigned()
            {
                seed ^= seed << 13;
                seed ^= seed >> 17;
                seed ^= seed << 5;
                return (int)seed * (1f / 2147483648f);
            }

            // Frequency glides exponentially from start to end. The pitch envelope
            // is independent of the amplitude envelope for short, weighty attacks.
            void Tone(double at, double length, double start, double end, float gain,
                      double attack = .002, double decay = 5, float pan = 0)
            {
                Render(at, length, start, end, gain, attack, decay, pan, false);
            }

            void Dust(double at, double length, double low, double high, float gain,
                      double attack = .0015, double decay = 5, float pan = 0)
            {
                Render(at, length, low, high, gain, attack, decay, pan, true);
            }

            void Render(double at, double length, double a, double b, float gain,
                        double attack, double decay, float pan, bool noise)
            {
                const double tau = 2 * Math.PI / Rate;
                int n = (int)(length * Rate);
                int first = (int)Math.Round(at * Rate) * channels;
                if (channels == 1) n = Math.Min(n, samples.Length - first);
                int rise = Math.Max(1, (int)(attack * Rate));
                int fade = Math.Max(1, n / 5);
                double phase = 0, glide = (a - b) * tau, target = b * tau;
                double step = Math.Exp(-6.0 / n);
                float env = gain, fall = (float)Math.Exp(-decay / n);
                float lo = 0, hi = 0, previous = 0;
                float hp = (float)(1 - Math.Exp(-a * tau));
                float lp = (float)(1 - Math.Exp(-b * tau));
                float left = 1f - Math.Max(0, pan), right = 1f + Math.Min(0, pan);
                for (int i = 0, j = first; i < n; i++, j += channels)
                {
                    float v;
                    if (noise)
                    {
                        hi += lp * (RandomSigned() - hi);
                        previous += lp * (hi - previous);
                        lo += hp * (previous - lo);
                        v = previous - lo;
                    }
                    else
                    {
                        v = (float)Math.Sin(phase);
                        phase += target + glide;
                        glide *= step;
                    }
                    v *= env;
                    if (i < rise) v *= (float)i / rise;
                    if (n - i <= fade) v *= (float)(n - 1 - i) / fade;
                    env *= fall;
                    if (j >= samples.Length) j -= samples.Length;
                    samples[j] += v * left;
                    if (channels == 2) samples[j + 1] += v * right;
                }
            }

            float[] Finish(float drive = .35f)
            {
                float peak = .0001f, smooth = 0f;
                for (int i = 0; i < samples.Length; i++)
                {
                    float x = samples[i];
                    x /= 1f + drive * Math.Abs(x);
                    // Tame the top octave of the metal attacks after saturation.
                    // Leave the circular stereo buffers free of filter startup transients.
                    if (channels == 1)
                    {
                        smooth += .69f * (x - smooth);
                        x = smooth;
                    }
                    samples[i] = x;
                    peak = Math.Max(peak, Math.Abs(x));
                }
                float scale = .92f / peak;
                for (int i = 0; i < samples.Length; i++) samples[i] *= scale;
                return samples;
            }

            public static float[] Gun(bool heavy, int take)
            {
                var s = new Synth(heavy ? .88 : .55, (uint)(56017 + take * 2719));
                double tune = 1 + (take - 1) * .032;
                // Gas jet, chamber crack, barrel resonance and pressure wave.
                s.Dust(0, .052, 1100, 6800, 1.58f, .00075, 6);
                s.Dust(.002, heavy ? .22 : .115, 240, 2950, 2.15f, .001, 5);
                s.Tone(.001, .074, 840 * tune, 238, .47f, .001);
                s.Tone(.003, heavy ? .34 : .207, heavy ? 154 : 201, (heavy ? 48 : 65) * tune, .99f, .003);
                s.Tone(.005, .145, 320 * tune, heavy ? 89 : 111, .39f, .002, 6);
                if (heavy)
                {
                    s.Dust(.009, .16, 530, 4700, 1.23f);
                    s.Dust(.021, .37, 80, 1150, 2.55f, .004);
                    s.Tone(.018, .29, 125, 56 * tune, .42f, .004);
                    s.Latch(.268, .19f, .72);
                    s.Dust(.273, .14, 350, 2950, .27f, .028, 2);
                    s.Latch(.394, .26f, .9);
                }
                else s.Latch(.058, .18f, 1.14);

                // Hard reflections off the panels followed by diffuse cliff returns.
                s.Dust(.037, .11, 450, 3350, .53f);
                s.Dust(.084, .19, 260, 1650, .48f, .006);
                s.Dust(.145, heavy ? .7 : .39, 105, 890, heavy ? .65f : .41f, .018, 4);
                s.Dust(.214, .32, 230, 1400, .17f, .011);
                return s.Finish(.78f);
            }

            void Latch(double t, float gain, double pitch)
            {
                Dust(t, .042, 640, 5600, gain);
                Tone(t, .041, 1730 * pitch, 830 * pitch, gain * .29f, .0009);
                Dust(t + .013, .054, 340, 2600, gain * .76f);
                Tone(t + .013, .077, 510 * pitch, 297 * pitch, gain * .24f);
            }

            public static float[] Boot(int take)
            {
                var s = new Synth(.264, (uint)(33191 + 763 * take));
                double toe = .039 + .007 * take;
                s.Dust(0, .126, 95, 1100, 1.16f, .004);
                s.Tone(.002, .132, 146 + take * 8, 71, .25f, .004);
                s.Tone(.005, .184, 301, 285 + 3 * take, .054f);
                s.Dust(toe, .16, 370, 3200, .41f, .011);
                s.Dust(toe + .025, .17, 680, 4800, .105f, .018, 3);
                return s.Finish();
            }

            void Bell(double t, double f, float gain, double duration, float pan = 0)
            {
                Tone(t, duration, f * 1.009, f, gain, .006, 4.8, pan);
                Tone(t, duration * .53, f * 2.007, f * 2, gain * .21f, .003, 6, pan);
                Tone(t + .076, duration, f * .998, f * .998, gain * .17f, .011, 5, -pan);
            }

            public static float[] Signal(string id)
            {
                var s = new Synth(id == "victory" ? 2.7 : id == "down" ? 1.24 :
                    id == "spawn" || id == "reload" ? .92 : id == "kill" ? .72 :
                    id == "head" || id == "hurt" || id == "jump" ? .41 : .216, 27931);
                switch (id)
                {
                    case "click":
                        s.Tone(0, .057, 1070, 640, .54f);
                        s.Dust(0, .039, 800, 4600, .64f);
                        s.Tone(.014, .1, 445, 440, .19f);
                        break;
                    case "reload":
                        s.Latch(0, .55f, .97);
                        s.Dust(.04, .29, 260, 1950, .53f, .042, 3);
                        s.Latch(.19, .28f, 1.33);
                        s.Dust(.32, .23, 460, 2800, .48f, .082, 2);
                        s.Latch(.46, .91f, .68);
                        s.Tone(.46, .16, 231, 113, .33f);
                        s.Latch(.68, .62f, .87);
                        s.Latch(.752, .76f, 1.08);
                        break;
                    case "hit": case "head":
                        s.Dust(0, .052, 720, 4300, .91f);
                        s.Tone(0, .068, 1240, 490, .32f, .001);
                        s.Tone(.012, .094, 730, 356, .28f);
                        if (id == "head") s.Bell(.026, 1174.66, .28f, .294);
                        break;
                    case "kill":
                        s.Tone(0, .183, 285, 83, .44f);
                        s.Bell(.012, 587.33, .35f, .33);
                        s.Bell(.092, 880, .32f, .53);
                        break;
                    case "down":
                        s.Tone(0, .88, 217, 46, .61f, .012);
                        s.Tone(.055, .81, 331, 66, .28f, .04);
                        s.Dust(.02, 1.19, 105, 1050, .96f, .045, 3);
                        break;
                    case "spawn":
                        s.Dust(0, .62, 300, 2350, .47f, .17, 2);
                        s.Bell(.066, 293.66, .29f, .58);
                        s.Bell(.172, 440, .31f, .6);
                        s.Bell(.274, 659.25, .21f, .56);
                        break;
                    case "victory":
                        double[] notes = { 293.66, 440, 587.33, 659.25, 880, 1174.66 };
                        for (int i = 0; i < notes.Length; i++)
                            s.Bell(.146 * i, notes[i], .36f - i * .026f, 1.76);
                        s.Tone(0, 1.32, 147, 146.83, .31f, .024, 3);
                        s.Tone(.57, 2, 74, 73.42, .32f, .061, 3);
                        s.Dust(.08, 2.54, 220, 2200, .46f, .55, 2.9);
                        break;
                    case "hurt":
                        s.Dust(0, .24, 130, 1570, 1.4f);
                        s.Tone(0, .29, 173, 58, .51f);
                        s.Tone(.114, .26, 121, 51, .26f, .007);
                        break;
                    case "switch":
                        s.Dust(0, .17, 320, 2560, .7f, .034, 3);
                        s.Latch(.11, .68f, .88);
                        break;
                    case "empty":
                        s.Latch(0, .78f, 1.25);
                        s.Tone(.019, .095, 342, 295, .18f);
                        break;
                    case "jump":
                        s.Dust(0, .13, 120, 1320, 1.1f);
                        s.Tone(0, .137, 87, 138, .18f);
                        s.Dust(.034, .37, 390, 2400, .53f, .068, 3.2);
                        break;
                }
                return s.Finish();
            }

            public static float[] Wind()
            {
                var s = new Synth(16, 93143, true);
                // Crossfading gusts, panel-edge whistles and a distant transponder.
                for (int i = 0; i < 8; i++)
                {
                    float pan = (i & 1) == 0 ? -.59f : .59f;
                    double t = i * 2;
                    s.Dust(t, 7.8, 58, 365 + i * 27, .91f, 2.6, 1.42, pan);
                    s.Dust(t + 1.3, 4.6, 410, 1380 + i * 120, .11f, 1.69, 1.9, -pan);
                    if (i % 3 == 0)
                        s.Tone(t + .55, 5.6, 289 + i, 297, .013f, 2.3, 1.6, pan);
                }
                s.Bell(4.52, 880, .008f, 1.4, -.7f);
                s.Bell(4.79, 659.25, .007f, 1.8, -.62f);
                return s.Finish();
            }

            public static float[] Theme()
            {
                // Daylink, 96 BPM. Dm9 / Bbmaj9 / Fmaj9 / C6/9.
                const double beat = .625;
                var s = new Synth(32 * beat, 74071, true);
                double[] bass = { 73.416, 58.27, 43.654, 65.406 };
                double[,] chords = {
                    { 174.61, 220, 261.63, 329.63 },
                    { 146.83, 174.61, 220, 261.63 },
                    { 130.81, 164.81, 220, 293.66 },
                    { 164.81, 196, 220, 293.66 }
                };
                int[] melody = { 2, 3, 1, 0, 2, 1, 3, 2 };
                for (int bar = 0; bar < 8; bar++)
                {
                    int c = bar / 2;
                    double t = bar * 4 * beat;
                    if ((bar & 1) == 0)
                    {
                        for (int k = 0; k < 4; k++)
                        {
                            double f = chords[c, k];
                            float p = (k % 2 == 0) ? -.54f : .54f;
                            s.Tone(t, 6.6, f, f, .079f, .63, 1.54, p);
                            s.Tone(t, 6.3, f * 1.004, f * 1.003, .064f, .84, 1.7, -p);
                        }
                    }
                    for (int b = 0; b < 4; b++)
                    {
                        double at = t + b * beat;
                        if (b == 0 || b == 2)
                        {
                            s.Tone(at, .31, 141, 49, .41f, .003);
                            s.Dust(at, .04, 340, 2100, .26f);
                            double f = bass[c] * (b == 2 && bar % 2 == 1 ? 1.5 : 1);
                            s.Tone(at + .038, 1.18, f, f, .215f, .041, 3.9);
                            s.Tone(at + .038, .72, f * 2, f * 2, .061f, .027);
                        }
                        else
                        {
                            s.Dust(at, .163, 730, 3630, .27f, .003, 5, -.16f);
                            s.Tone(at, .098, 414, 183, .069f);
                        }
                        s.Dust(at + .51 * beat, .107, 2200, 6200, .089f, .002, 5, .37f);
                        if (b == 3 && bar % 2 == 1)
                            s.Dust(at + .76 * beat, .076, 1900, 5200, .053f, .002, 5, -.41f);
                    }
                    double note = chords[c, melody[bar]] * 2;
                    s.Bell(t + .75 * beat, note, .107f, 1.43, -.29f);
                    s.Bell(t + 1.5 * beat, note, .035f, 1.07, .62f);
                    if (bar != 7)
                        s.Bell(t + 2.5 * beat, chords[c, melody[7 - bar]] * 2, .079f, 1.35, .36f);
                }
                return s.Finish(.48f);
            }
        }
    }
}
