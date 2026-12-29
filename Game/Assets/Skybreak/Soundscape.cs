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
            "spawn", "victory", "hurt", "switch", "empty", "jump", "reload_done",
            "bolt", "butterfly", "knife_slash", "knife_heavy", "knife_hit",
            "pin", "throw", "bounce", "explode"
        };

        const int Takes = 3, Weapons = 8;
        const int WindFrames = 16 * Rate, ThemeFrames = 20 * Rate;
        const int MenuBlock = 16384, QuietBlock = 4096; // Stereo frames, not interleaved sample indices.

        readonly struct Sample
        {
            public readonly AudioClip clip;
            public readonly double seconds;
            public Sample(AudioClip clip, int frames) { this.clip = clip; seconds = (double)frames / Rate; }
        }

        struct Voice
        {
            public AudioSource source;
            public double until;
        }

        readonly Sample[,] shots = new Sample[Weapons, Takes];
        readonly Sample[,] field = new Sample[Weapons, Takes];
        readonly Sample[] steps = new Sample[4];
        readonly Dictionary<string, Sample> cues = new Dictionary<string, Sample>(32);
        readonly List<AudioClip> owned = new List<AudioClip>(42);
        readonly int[] next = new int[Weapons * 2];
        Voice[] local, world, feedback;
        AudioSource air, score;
        GameObject rack;
        Task beds;
        float[] wind, theme;
        int offset;
        bool menu;
        uint variation = 7109;
        int foot, previousGun = -1;
        double lastPlayer = -1, lastField = -1, lastContact = -1;
        public float MusicLevel { get; set; } = .85f;
        public float SfxLevel { get; set; } = 1f;
        public float AmbientLevel { get; set; } = .85f;
        public float CueLevel { get; set; } = 1f;
        public bool CombatMusicEnabled { get; set; }
        public int AudioProfile { get; set; }

        public void Init()
        {
            if (rack != null) return;
            rack = new GameObject("Relay 09 Audio");
            rack.transform.SetParent(transform, false);
            rack.SetActive(isActiveAndEnabled);
            air = Source("Ridge wind", false, 140);
            score = Source("Relay theme", false, 100);
            local = Pool("Player", 8, false, 42);
            world = Pool("Field", 16, true, 110);
            feedback = Pool("Feedback", 6, false, 32);

            // 支持 Resources/Audio/ 外部真实音频热覆盖（无外部文件时自动无缝回退内置 DSP 合成）。
            AudioClip extWind = TryExternal("wind");
            AudioClip extTheme = TryExternal("theme");
            air.clip = extWind != null ? extWind : Create("Across the array", WindFrames, 2);
            score.clip = extTheme != null ? extTheme : Create("Daylink", ThemeFrames, 2);
            air.loop = score.loop = true;
            air.volume = score.volume = 0f;
            if (extWind == null || extTheme == null)
            {
                var w = wind = extWind == null ? new float[WindFrames * 2] : null;
                var m = theme = extTheme == null ? new float[ThemeFrames * 2] : null;
                beds = Task.Run(() => { if (w != null) Synth.Wind(w); if (m != null) Synth.Theme(m); });
            }

            // Every weapon and variation is playable when Init returns. Short field
            // copies keep long local reflections out of crowded positional channels.
            for (int gun = 0; gun < Weapons; gun++)
            {
                if (gun >= 6) continue;
                string name = gun == 1 ? "Scatter" : gun == 2 ? "VX-45" : gun == 3 ? "MR-12" : gun == 4 ? "SR-9" : gun == 5 ? "P-19" : "Rifle";
                AudioClip extShot = TryExternal("shot_" + gun);
                for (int v = 0; v < Takes; v++)
                {
                    if (extShot != null)
                    {
                        shots[gun, v] = field[gun, v] = new Sample(extShot, Mathf.Max(1, Mathf.RoundToInt(extShot.length * Rate)));
                        continue;
                    }
                    float[] pcm = Synth.Gun(gun, v);
                    shots[gun, v] = Upload(name, pcm);
                    int frames = Synth.FieldCut(gun, pcm);
                    field[gun, v] = Upload(name + " / field", pcm.AsSpan(0, frames));
                }
            }
            for (int v = 0; v < steps.Length; v++)
            {
                AudioClip extStep = TryExternal("step_" + v) ?? TryExternal("step");
                steps[v] = extStep != null ? new Sample(extStep, Mathf.Max(1, Mathf.RoundToInt(extStep.length * Rate))) : Upload("Deck", Synth.Boot(v));
            }
            foreach (string id in Ids)
            {
                AudioClip extCue = id == "explode" ? (TryExternal("nade_boom") ?? TryExternal("explode"))
                    : id == "butterfly" ? (TryExternal("knife_draw") ?? TryExternal("butterfly"))
                    : id == "knife_heavy" ? (TryExternal("knife_swing") ?? TryExternal("knife_heavy"))
                    : id == "throw" ? (TryExternal("nade_throw") ?? TryExternal("throw"))
                    : TryExternal(id);
                cues.Add(id, extCue != null ? new Sample(extCue, Mathf.Max(1, Mathf.RoundToInt(extCue.length * Rate))) : Upload(id, Synth.Signal(id)));
            }
            BindExtendedCue("nade_throw", "throw");
            BindExtendedCue("knife_draw", "butterfly");
            BindExtendedCue("knife_swing", "knife_slash");
            BindExtendedCue("streak_up", "kill");
            BindExtendedCue("pierce_multi", "head");
            BindExtendedCue("low_ammo", "empty");
            BindExtendedCue("slide", "jump");
        }

        void BindExtendedCue(string id, string fallbackId)
        {
            AudioClip extCue = TryExternal(id);
            if (extCue != null)
                cues[id] = new Sample(extCue, Mathf.Max(1, Mathf.RoundToInt(extCue.length * Rate)));
            else if (cues.TryGetValue(fallbackId, out var fallback))
                cues[id] = fallback;
        }

        static AudioClip TryExternal(string key) => RuntimeAssetCache.Optional<AudioClip>("Audio/" + key, "soundscape");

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

        Voice[] Pool(string label, int count, bool positional, int priority)
        {
            var pool = new Voice[count];
            for (int i = 0; i < count; i++) pool[i].source = Source(label, positional, priority);
            return pool;
        }

        AudioClip Create(string label, int frames, int channels)
        {
            var clip = AudioClip.Create(label, frames, channels, Rate, false);
            owned.Add(clip);
            return clip;
        }

        Sample Upload(string label, ReadOnlySpan<float> data)
        {
            var clip = Create(label, data.Length, 1);
            if (!clip.SetData(data, 0)) Debug.LogError("Could not upload " + label, this);
            return new Sample(clip, data.Length);
        }

        public void Menu(bool on)
        {
            if (on && !menu && rack != null) ResetVoices();
            menu = on;
        }

        void ResetVoices()
        {
            Stop(local);
            Stop(world);
            Stop(feedback);
            lastPlayer = lastField = lastContact = -1;
            previousGun = -1;
        }

        static void Stop(Voice[] pool)
        {
            for (int i = 0; i < pool.Length; i++)
            {
                if (pool[i].until > 0) pool[i].source.Stop();
                pool[i].until = 0;
            }
        }

        void UploadBlock(AudioSource source, ref float[] data, int frames)
        {
#if ENABLE_PROFILER
            using var scope = BackgroundUpload.Auto();
#endif
            int n = Math.Min(frames, data.Length / 2 - offset);
            if (!source.clip.SetData(data.AsSpan(offset * 2, n * 2), offset))
            {
                Debug.LogError("Could not upload background audio", this);
                source.clip = null;
                data = null;
                offset = 0;
                return;
            }
            offset += n;
            if (offset == data.Length / 2)
            {
                data = null;
                offset = 0;
            }
        }

#if ENABLE_PROFILER
        static readonly Unity.Profiling.ProfilerMarker BackgroundUpload =
            new Unity.Profiling.ProfilerMarker("Soundscape.BackgroundUpload");
#endif

        // After Relay.Update has sent this frame's shots. Never wait, synthesize,
        // allocate a clip, or copy a full stereo track on the combat path.
        void LateUpdate()
        {
            if (rack == null) return;
            if (beds != null)
            {
                if (!beds.IsCompleted) return;
                var done = beds;
                beds = null;
                if (done.IsFaulted || done.IsCanceled)
                {
                    if (done.IsFaulted) Debug.LogException(done.Exception, this);
                    wind = theme = null;
                    air.clip = score.clip = null;
                    return;
                }
            }
            bool inFirefight = !menu && AudioSettings.dspTime - Math.Max(lastPlayer, lastField) < .35;
            if (wind != null)
            {
                if (!inFirefight) UploadBlock(air, ref wind, menu ? MenuBlock : QuietBlock);
            }
            else if (theme != null)
            {
                if (!inFirefight) UploadBlock(score, ref theme, menu ? MenuBlock : QuietBlock);
            }

            float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
            float ambScale = Mathf.Clamp01(AmbientLevel) * (AudioProfile == 1 ? .62f : AudioProfile == 2 ? 1.15f : 1f);
            if (air.clip != null)
            {
                if (!air.isPlaying) air.Play();
                float goal = (menu ? .038f : .068f) * ambScale;
                if (air.volume != goal) air.volume = Mathf.MoveTowards(air.volume, goal, dt * .12f);
            }
            if (theme != null || score.clip == null) return;
            float musicScale = Mathf.Clamp01(MusicLevel);
            bool wantMusic = (menu || CombatMusicEnabled) && musicScale > .001f;
            if (wantMusic && !score.isPlaying) score.Play();
            float musicGoal = wantMusic ? (menu ? .24f : .085f) * musicScale : 0f;
            if (wantMusic || score.volume > 0f)
            {
                score.volume = Mathf.MoveTowards(score.volume, musicGoal, dt * (wantMusic ? .28f : .55f));
                if (!wantMusic && score.volume <= 0f && score.isPlaying) score.Stop();
            }
        }

        void Play(Voice[] pool, Sample sample, Vector3 pos, float volume, float pitchRange, double now)
        {
            // Durations are known for these non-streamed one-shots. Scan managed
            // deadlines rather than querying every native voice for every trigger.
            int busy = 0, slot = -1;
            for (int i = 0; i < pool.Length; i++)
            {
                if (pool[i].until > now) busy++;
                else if (slot < 0) slot = i;
            }
            if (slot < 0) return;
            ref Voice voice = ref pool[slot];
            AudioSource source = voice.source;
            if (pool == world) source.transform.position = pos;
            variation = unchecked(variation * 1664525u + 1013904223u);
            float pitch = 1f + ((variation >> 16) / 32768f - 1f) * pitchRange;
            source.pitch = pitch;
            source.volume = volume / (1f + busy * (pool == world ? .112f : .075f));
            source.clip = sample.clip;
            voice.until = now + sample.seconds / pitch + .009;
            source.Play();
        }

        static float GunGain(int gun, bool mine, double gap, bool same)
        {
            if (!mine)
            {
                float gain = gun == 4 ? .30f : gun == 1 ? .25f : gun == 2 ? .142f : gun == 3 ? .153f : gun == 5 ? .165f : gun >= 6 ? .14f : .2f;
                return gap < .026 ? gain * .62f : gain;
            }
            if (gun == 2) return same && gap < .115 ? .275f : .347f;
            float localGain = gun == 4 ? .62f : gun == 1 ? .54f : gun == 3 ? .433f : gun == 5 ? .38f : gun >= 6 ? .28f : .46f;
            return gap < .034 ? localGain * .83f : localGain;
        }

        public void Shot(Vector3 pos, int weapon, bool mine)
        {
            if (rack == null || !isActiveAndEnabled) return;
            if ((uint)weapon >= Weapons) weapon = 0;
            int bank = weapon + (mine ? 0 : Weapons);
            int take = next[bank];
            next[bank] = (take + 1) % Takes;
            double now = AudioSettings.dspTime;
            float sfxScale = Mathf.Clamp01(SfxLevel) * (AudioProfile == 2 ? 1.14f : AudioProfile == 1 ? .90f : 1f);
            float gain = GunGain(weapon, mine, now - (mine ? lastPlayer : lastField), weapon == previousGun) * sfxScale;
            if (gain <= .001f) return;
            if (mine) { lastPlayer = now; previousGun = weapon; }
            else lastField = now;
            Sample sample = mine ? shots[weapon, take] : field[weapon, take];
            if (sample.clip == null) return;
            float spread = weapon == 2 ? .025f : weapon == 3 ? .017f : .037f;
            Play(mine ? local : world, sample, pos, gain, spread, now);
        }

        public void Step(Vector3 pos, bool mine, bool crouch = false)
        {
            if (rack == null || !isActiveAndEnabled) return;
            float stepScale = Mathf.Clamp01(AmbientLevel) * (AudioProfile == 1 ? 1.38f : 1f);
            float gain = (mine ? .123f : .15f) * (crouch ? .55f : 1f) * stepScale;
            if (gain <= .001f) return;
            Play(mine ? local : world, steps[foot++ & 3], pos, gain, .085f, AudioSettings.dspTime);
        }

        public void Explode(Vector3 pos)
        {
            if (rack == null || !isActiveAndEnabled || !cues.TryGetValue("explode", out var clip)) return;
            float sfxScale = Mathf.Clamp01(SfxLevel) * (AudioProfile == 2 ? 1.18f : 1f);
            if (sfxScale <= .001f) return;
            Play(world, clip, pos, .78f * sfxScale, .04f, AudioSettings.dspTime);
        }

        public void Bounce(Vector3 pos)
        {
            if (rack == null || !isActiveAndEnabled || !cues.TryGetValue("bounce", out var clip)) return;
            float sfxScale = Mathf.Clamp01(SfxLevel);
            if (sfxScale <= .001f) return;
            Play(world, clip, pos, .28f * sfxScale, .09f, AudioSettings.dspTime);
        }

        public void PreviewAudio()
        {
            if (rack == null || !isActiveAndEnabled) return;
            Shot(Vector3.zero, 0, true);
            Cue("head");
        }

        public void Cue(string id)
        {
            if (rack == null || !isActiveAndEnabled || id == null || !cues.TryGetValue(id, out var clip)) return;
            float gain = .16f;
            double now = AudioSettings.dspTime;
            switch (id)
            {
                case "hit": case "head":
                    if (id == "hit" && now - lastContact < .035) return;
                    lastContact = now;
                    gain = id == "head" ? .235f : .19f;
                    break;
                case "click": case "empty": gain = .105f; break;
                case "reload_done": case "bolt": case "butterfly": case "pin": gain = .20f; break;
                case "knife_draw": gain = .21f; break;
                case "knife_slash": case "knife_swing": case "knife_heavy": case "throw": gain = .22f; break;
                case "nade_throw": gain = .24f; break;
                case "knife_hit": gain = .26f; break;
                case "streak_up": gain = .22f; break;
                case "pierce_multi": gain = .25f; break;
                case "low_ammo": gain = .11f; break;
                case "slide": gain = .20f; break;
                case "explode": gain = .44f; break;
                case "victory": case "down": case "spawn": gain = .255f; break;
                case "hurt": gain = .21f; break;
            }
            bool isCombatSfx = id == "reload" || id == "reload_done" || id == "bolt" || id == "butterfly" || id == "knife_draw" || id == "pin" || id == "knife_slash" || id == "knife_swing" || id == "knife_heavy" || id == "knife_hit" || id == "throw" || id == "nade_throw" || id == "explode" || id == "jump" || id == "slide" || id == "switch" || id == "empty";
            float bus = isCombatSfx ? Mathf.Clamp01(SfxLevel) : Mathf.Clamp01(CueLevel);
            gain *= bus;
            if (gain <= .001f) return;
            Play(feedback, clip, Vector3.zero, gain, 0f, now);
        }

        void OnDisable()
        {
            if (rack == null) return;
            ResetVoices();
            rack.SetActive(false);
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

            Synth(float[] stereo, uint seed)
            {
                this.seed = seed;
                channels = 2;
                samples = stereo;
            }

            Synth(double duration, uint seed)
            {
                this.seed = seed;
                channels = 1;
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

            // The full local take has already been copied into its clip. Reuse
            // its buffer to taper distant reflections without allocating another.
            public static int FieldCut(int gun, float[] pcm)
            {
                int end = gun == 4 ? 6200 : gun == 1 ? 5856 : gun == 2 ? 2544 : gun == 3 ? 5712 : gun == 5 ? 3100 : gun >= 6 ? 2100 : 4248;
                if (end > pcm.Length) end = pcm.Length;
                int fade = gun == 2 ? 624 : 1152;
                for (int i = 0; i < fade; i++)
                {
                    float t = i / (float)(fade - 1);
                    pcm[end - 1 - i] *= t * t * (3f - 2f * t);
                }
                return end;
            }

            static float[] Compact(int take)
            {
                // VX-45. A short bright vent, light chamber snap and heel of the
                // slide return inside one 69 ms cycle. No second sharp report.
                var s = new Synth(.153, (uint)(81991 + 1543 * take));
                double tune = 1 + (take - 1) * .041;
                s.Dust(0, .022, 1450, 5750, 1.26f, .00085, 5.3);
                s.Dust(.0008, .055, 430, 3400, 1.74f, .0011, 4.9);
                s.Tone(.0006, .023, 1260 * tune, 496, .39f, .0009, 5.6);
                s.Tone(.0016, .057, 407 * tune, 162 * tune, .69f, .0017, 4.7);
                s.Tone(.003, .079, 226, 105 * tune, .52f, .0021, 5.2);
                s.Dust(.009, .056, 135, 1640, 1.22f, .002, 4.1);
                double click = .021 + .0014 * take;
                s.Dust(click, .023, 790, 4370, .34f, .001, 5.3);
                s.Tone(click + .0005, .022, 1680 * tune, 1090, .101f, .00065, 5.6);
                s.Dust(.038, .029, 390, 2260, .34f, .002, 4.6);
                s.Tone(.04, .029, 580 * tune, 253, .082f, .0015, 5);
                s.Dust(.050, .101, 170, 1250, .37f, .009, 5);
                return s.Finish(.6f);
            }

            static float[] Precision(int take)
            {
                // MR-12. Low filtered pressure and a pair of delayed, offset
                // metal contacts. Keep the return audible between 310 ms shots.
                var s = new Synth(.452, (uint)(115399 + 2347 * take));
                double tune = 1 + (take - 1) * .023;
                s.Dust(0, .039, 750, 2450, .59f, .0015, 5.4);
                s.Dust(.0008, .093, 168, 1410, 2.13f, .0021, 5.3);
                s.Dust(.004, .208, 58, 631, 2.49f, .0054, 5.2);
                s.Tone(.001, .052, 521 * tune, 187, .31f, .0013, 6);
                s.Tone(.0024, .174, 191 * tune, 66 * tune, .86f, .0037, 5.5);
                s.Tone(.005, .235, 117 * tune, 46, .47f, .0058, 5.3);
                s.Dust(.021, .087, 453, 2040, .57f, .005, 4.6);
                double unlock = .048 + .002 * take;
                s.Latch(unlock, .33f, .66 * tune);
                s.Tone(unlock, .095, 277 * tune, 121, .29f, .0023, 4.8);
                s.Dust(unlock + .017, .119, 267, 1520, .52f, .017, 3.9);
                s.Dust(.117, .086, 143, 1840, .89f, .0024, 5.3);
                s.Tone(.119, .074, 414 * tune, 193, .194f, .0012, 5.4);
                s.Latch(.133, .215f, .85 * tune);
                s.Dust(.078, .174, 157, 1020, .66f, .018, 4.6);
                s.Dust(.142, .302, 89, 735, .55f, .034, 4.4);
                return s.Finish(.64f);
            }

            static float[] Sniper(int take)
            {
                // SR-9 重型栓动狙击枪：高能膛口爆音 + 深沉低频冲击 + 远山回响
                var s = new Synth(.98, (uint)(149287 + 3191 * take));
                double tune = 1 + (take - 1) * .022;
                s.Dust(0, .058, 900, 6600, 1.95f, .0007, 5.4);
                s.Dust(.001, .26, 180, 2600, 2.65f, .0012, 4.8);
                s.Dust(.006, .42, 48, 880, 2.95f, .004, 4.5);
                s.Tone(.001, .09, 680 * tune, 145, .62f, .001, 5.2);
                s.Tone(.003, .38, 132 * tune, 38 * tune, 1.28f, .0028, 4.6);
                s.Tone(.012, .26, 240 * tune, 62, .48f, .003, 5.1);
                s.Dust(.045, .18, 360, 2400, .72f, .008, 4.2);
                s.Dust(.16, .74, 85, 760, .82f, .022, 3.8);
                return s.Finish(.84f);
            }

            static float[] Pistol(int take)
            {
                // P-19 战术半自动手枪：干脆利落的 9mm 枪口爆音 + 轻快套筒回膛声
                var s = new Synth(.32, (uint)(164513 + 1789 * take));
                double tune = 1 + (take - 1) * .034;
                s.Dust(0, .034, 1300, 6400, 1.48f, .0006, 5.8);
                s.Dust(.001, .085, 340, 3200, 1.82f, .001, 5.1);
                s.Tone(.001, .048, 1080 * tune, 290, .42f, .0008, 5.5);
                s.Tone(.002, .13, 248 * tune, 82 * tune, .82f, .002, 5.0);
                s.Latch(.036, .26f, 1.28 * tune);
                s.Dust(.045, .14, 380, 2200, .38f, .008, 4.4);
                return s.Finish(.68f);
            }

            static float[] Knife(int take)
            {
                var s = new Synth(.18, (uint)(181301 + 911 * take));
                s.Dust(0, .14, 420, 2600, .95f, .016, 4.2);
                s.Tone(.01, .08, 620, 210, .18f, .006, 5.0);
                return s.Finish(.35f);
            }

            public static float[] Gun(int weapon, int take)
            {
                if (weapon == 2) return Compact(take);
                if (weapon == 3) return Precision(take);
                if (weapon == 4) return Sniper(take);
                if (weapon == 5) return Pistol(take);
                if (weapon >= 6) return Knife(take);
                bool heavy = weapon == 1;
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
                var s = new Synth(id == "victory" ? 2.7 : id == "down" ? 1.24 : id == "explode" ? 1.18 :
                    id == "spawn" || id == "reload" ? .92 : id == "bolt" ? .82 : id == "kill" ? .72 :
                    id == "head" || id == "hurt" || id == "jump" || id == "butterfly" ? .42 :
                    id == "knife_heavy" || id == "throw" ? .32 : .24, 27931);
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
                    case "reload_done":
                        s.Latch(0, .72f, .76);
                        s.Tone(.018, .12, 231, 113, .27f, .001, 5.2);
                        break;
                    case "hit": case "head":
                        s.Dust(0, .048, 860, 4900, 1.02f, .0008, 5.5);
                        s.Tone(0, .064, 1340, 520, .36f, .0009);
                        s.Tone(.010, .088, 760, 340, .30f);
                        if (id == "head")
                        {
                            s.Tone(0, .07, 2349.32, 1760, .24f, .0008, 6.2);
                            s.Bell(.018, 1174.66, .34f, .31);
                            s.Bell(.036, 1760.0, .22f, .26);
                        }
                        break;
                    case "kill":
                        s.Tone(0, .19, 260, 68, .52f, .0015, 4.8);
                        s.Bell(.010, 587.33, .38f, .34);
                        s.Bell(.078, 880.0, .35f, .46);
                        s.Bell(.146, 1174.66, .24f, .52);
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
                    case "bolt":
                        // 提栓 -> 后拉退壳 -> 前推闭锁三段金属拉栓音
                        s.Latch(.22, .68f, 1.12);
                        s.Dust(.27, .14, 520, 3200, .56f, .015, 3.4);
                        s.Latch(.44, .82f, .86);
                        s.Tone(.46, .09, 980, 420, .22f, .002, 5.2);
                        s.Latch(.62, .92f, 1.04);
                        break;
                    case "butterfly":
                        // 蝴蝶刀双柄旋转开合的清脆金属撞击音
                        s.Dust(0, .09, 700, 4200, .48f, .01, 4.2);
                        s.Latch(.05, .74f, 1.48);
                        s.Tone(.055, .045, 2420, 1580, .24f, .001, 6.2);
                        s.Latch(.16, .82f, 1.32);
                        s.Tone(.165, .055, 2180, 1360, .26f, .001, 6.0);
                        s.Latch(.28, .95f, 1.56);
                        s.Tone(.285, .06, 2650, 1740, .28f, .001, 5.8);
                        break;
                    case "knife_slash":
                        s.Dust(0, .16, 480, 3100, 1.15f, .014, 4.6);
                        s.Tone(.012, .09, 760, 240, .22f, .005, 5.2);
                        break;
                    case "knife_heavy":
                        s.Dust(0, .24, 240, 2200, 1.35f, .022, 3.8);
                        s.Tone(.015, .14, 460, 135, .34f, .008, 4.5);
                        s.Latch(.04, .38f, 1.38);
                        break;
                    case "knife_hit":
                        s.Dust(0, .08, 520, 4800, 1.22f, .001, 5.2);
                        s.Tone(0, .11, 1480, 320, .42f, .001, 5.4);
                        s.Tone(.01, .14, 260, 74, .58f, .002, 4.8);
                        break;
                    case "pin":
                        s.Latch(0, .85f, 1.52);
                        s.Tone(.015, .06, 2680, 1720, .26f, .001, 6.0);
                        break;
                    case "throw":
                        s.Dust(0, .24, 280, 2100, 1.12f, .025, 3.8);
                        s.Tone(.01, .16, 420, 145, .24f, .01, 4.2);
                        break;
                    case "bounce":
                        s.Tone(0, .065, 1680, 920, .38f, .001, 7.5);
                        s.Dust(0, .04, 620, 3200, .42f, .002, 6.2);
                        break;
                    case "explode":
                        s.Dust(0, .12, 160, 4800, 2.4f, .001, 5.2);
                        s.Dust(.01, .52, 48, 1250, 3.1f, .005, 4.2);
                        s.Tone(0, .48, 138, 34, 1.65f, .002, 4.5);
                        s.Tone(.015, .36, 220, 52, .75f, .004, 4.8);
                        s.Dust(.14, .92, 65, 820, 1.05f, .028, 3.5);
                        break;
                }
                return s.Finish();
            }

            public static void Wind(float[] pcm)
            {
                var s = new Synth(pcm, 93143);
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
                s.Finish();
            }

            public static void Theme(float[] pcm)
            {
                // Daylink, 96 BPM. Dm9 / Bbmaj9 / Fmaj9 / C6/9.
                const double beat = .625;
                var s = new Synth(pcm, 74071);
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
                    s.Bell(t + .75 * beat, note, .118f, 1.46, -.31f);
                    s.Bell(t + 1.5 * beat, note, .044f, 1.12, .62f);
                    if (bar != 7)
                        s.Bell(t + 2.5 * beat, chords[c, melody[7 - bar]] * 2, .088f, 1.38, .38f);
                    if (bar >= 4)
                    {
                        // Second half harmonic lift: airy upper-octave arpeggio sparkle.
                        s.Bell(t + 1.0 * beat, chords[c, (bar + 1) & 3] * 4, .034f, .92, .48f);
                        s.Bell(t + 3.0 * beat, chords[c, (bar + 2) & 3] * 4, .038f, 1.08, -.46f);
                    }
                }
                s.Finish(.52f);
            }
        }
    }
}
