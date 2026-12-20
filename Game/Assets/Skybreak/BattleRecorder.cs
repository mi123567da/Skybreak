using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Skybreak
{
    public sealed partial class Relay
    {
        BattleRecordFile battleRecord;
        float battleRecordStart;

        bool BattleRecording => hosting && battleRecord != null && battleRecord.IsOpen;

        static void RecordString(StringBuilder json, string value) => json.Append(BattleRecordJson.Quote(value));
        static void RecordSeparator(StringBuilder json)
        {
            if (json.Length != 0 && json[json.Length - 1] != '{' && json[json.Length - 1] != '[') json.Append(',');
        }
        static void RecordField(StringBuilder json, string name, string value, bool comma = true)
        {
            RecordSeparator(json); json.Append(BattleRecordJson.Quote(name)).Append(':');
            RecordString(json, value);
        }
        static void RecordField(StringBuilder json, string name, int value, bool comma = true)
        {
            RecordSeparator(json); json.Append(BattleRecordJson.Quote(name)).Append(':').Append(value.ToString(CultureInfo.InvariantCulture));
        }
        static void RecordField(StringBuilder json, string name, float value, bool comma = true)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) value = 0;
            RecordSeparator(json); json.Append(BattleRecordJson.Quote(name)).Append(':')
                .Append(value.ToString("0.####", CultureInfo.InvariantCulture));
        }
        static void RecordField(StringBuilder json, string name, bool value, bool comma = true)
        {
            RecordSeparator(json); json.Append(BattleRecordJson.Quote(name)).Append(':').Append(value ? "true" : "false");
        }
        static void RecordVector(StringBuilder json, string name, Vector3 value)
        {
            RecordSeparator(json); json.Append(BattleRecordJson.Quote(name)).Append(':')
                .Append('[');
            RecordNumber(json, value.x); json.Append(',');
            RecordNumber(json, value.y); json.Append(',');
            RecordNumber(json, value.z); json.Append(']');
        }
        static void RecordNumber(StringBuilder json, float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) value = 0;
            json.Append(value.ToString("0.####", CultureInfo.InvariantCulture));
        }
        static void RecordArrayStart(StringBuilder json, string name)
        {
            RecordSeparator(json); json.Append(BattleRecordJson.Quote(name)).Append(':').Append('[');
        }
        static void RecordObjectStart(StringBuilder json, bool first)
        {
            if (!first) json.Append(',');
            json.Append('{');
        }

        double RecordTime => Math.Max(0, Time.unscaledTime - battleRecordStart);

        static string RecordOption()
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-skyRecord");
            return index < 0 || index + 1 >= args.Length ? "" : args[index + 1];
        }

        static string RecordPath()
        {
            string option = (RecordOption() ?? "").Trim().Trim('"');
            if (option.Length == 0 || option.Equals("no", StringComparison.OrdinalIgnoreCase) ||
                option.Equals("false", StringComparison.OrdinalIgnoreCase) || option == "0") return "";
            if (option.Equals("yes", StringComparison.OrdinalIgnoreCase) || option.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                string root = Path.Combine(Directory.GetCurrentDirectory(), "Records");
                string name = "Skybreak-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture) +
                    "-" + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture) + ".skylog";
                return Path.Combine(root, name);
            }
            string path = Path.GetFullPath(option);
            return Path.GetExtension(path).Length == 0 ? path + ".skylog" : path;
        }

        static string UniqueRecordPath(string path)
        {
            if (!File.Exists(path)) return path;
            string directory = Path.GetDirectoryName(path) ?? Directory.GetCurrentDirectory();
            string stem = Path.GetFileNameWithoutExtension(path);
            string extension = Path.GetExtension(path);
            for (int suffix = 2; suffix < 10000; suffix++)
            {
                string candidate = Path.Combine(directory, stem + "-" + suffix + extension);
                if (!File.Exists(candidate)) return candidate;
            }
            throw new IOException("Could not choose a new battle record path.");
        }

        void StartBattleRecord()
        {
            StopBattleRecord("replaced");
            string path = RecordPath();
            if (path.Length == 0) return;
            try
            {
                path = UniqueRecordPath(path);
                battleRecord = new BattleRecordFile();
                battleRecordStart = Time.unscaledTime;
                var header = new StringBuilder(512);
                header.Append('{').Append(BattleRecordJson.Quote("type")).Append(':'); RecordString(header, "header");
                RecordField(header, "format", 1); RecordField(header, "game", "SKYBREAK");
                RecordField(header, "version", Application.version);
                RecordField(header, "createdUtc", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                RecordField(header, "stage", stage); RecordField(header, "sector", Sectors[stage]); RecordField(header, "goal", goal);
                RecordField(header, "host", playerName); RecordPlayers(header, false); header.Append('}');
                battleRecord.Open(path, header.ToString());
                Debug.Log("[Skybreak] Battle record path=" + path);
            }
            catch (Exception ex)
            {
                battleRecord?.Dispose(); battleRecord = null;
                Debug.LogWarning("[Skybreak] Battle record disabled: " + ex.Message);
            }
        }

        void StopBattleRecord(string reason)
        {
            if (battleRecord == null) return;
            try
            {
                var footer = new StringBuilder(192);
                footer.Append('{').Append(BattleRecordJson.Quote("type")).Append(':'); RecordString(footer, "footer");
                RecordField(footer, "t", (float)RecordTime); RecordField(footer, "reason", reason ?? "closed");
                RecordField(footer, "events", battleRecord.EventCount, false); footer.Append('}');
                battleRecord.Close(footer.ToString());
            }
            catch (Exception ex) { Debug.LogWarning("[Skybreak] Battle record close failed: " + ex.Message); battleRecord.Dispose(); }
            finally { battleRecord = null; }
        }

        void RecordEvent(string type, Action<StringBuilder> fields)
        {
            if (!BattleRecording) return;
            try
            {
                var json = new StringBuilder(512);
                json.Append('{').Append(BattleRecordJson.Quote("type")).Append(':'); RecordString(json, type);
                RecordField(json, "t", (float)RecordTime);
                fields?.Invoke(json);
                json.Append('}');
                battleRecord.Append(json.ToString());
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Skybreak] Battle record write failed: " + ex.Message);
                StopBattleRecord("write-error");
            }
        }

        void RecordPlayers(StringBuilder json, bool includeState)
        {
            RecordArrayStart(json, "players");
            bool first = true;
            foreach (var p in roster)
            {
                RecordObjectStart(json, first); first = false;
                RecordField(json, "id", p.id); RecordField(json, "name", p.name); RecordField(json, "bot", p.bot);
                if (p.peer >= 0) RecordField(json, "peer", p.peer);
                if (includeState)
                {
                    RecordField(json, "life", p.life); RecordVector(json, "pos", p.Pos);
                    RecordField(json, "yaw", p.yaw); RecordField(json, "pitch", p.pitch); RecordField(json, "hp", p.hp);
                    RecordField(json, "kills", p.kills); RecordField(json, "deaths", p.deaths); RecordField(json, "gun", p.gun);
                    RecordField(json, "shield", p.shield); RecordField(json, "respawn", p.respawn);
                }
                json.Append('}');
            }
            json.Append(']');
        }

        void RecordRoundStart()
        {
            RecordEvent("round_start", json =>
            {
                RecordField(json, "round", round); RecordField(json, "stage", stage); RecordField(json, "goal", goal);
                RecordField(json, "remaining", remaining); RecordPlayers(json, false);
            });
        }

        void RecordRoundEnd()
        {
            RecordEvent("round_end", json =>
            {
                RecordField(json, "round", round); RecordField(json, "winner", winner);
                RecordField(json, "remaining", remaining); RecordPlayers(json, true);
            });
        }

        void RecordJoin(Pilot p)
        {
            RecordEvent("join", json =>
            {
                RecordField(json, "id", p.id); RecordField(json, "peer", p.peer); RecordField(json, "name", p.name);
                RecordField(json, "bot", p.bot);
            });
        }

        void RecordLeave(Pilot p, int peer)
        {
            if (p == null) return;
            RecordEvent("leave", json =>
            {
                RecordField(json, "id", p.id); RecordField(json, "peer", peer); RecordField(json, "name", p.name);
            });
        }

        void RecordSpawn(Pilot p)
        {
            RecordEvent("spawn", json =>
            {
                RecordField(json, "id", p.id); RecordField(json, "life", p.life); RecordVector(json, "pos", p.Pos);
                RecordField(json, "yaw", p.yaw); RecordField(json, "bot", p.bot);
            });
        }

        void RecordShot(Pilot p, Vector3 end, bool flesh)
        {
            RecordEvent("shot", json =>
            {
                RecordField(json, "id", p.id); RecordField(json, "life", p.life); RecordField(json, "gun", p.gun);
                RecordVector(json, "end", end); RecordField(json, "flesh", flesh);
            });
        }

        void RecordDamage(Pilot a, Pilot b, int amount, bool head, bool died)
        {
            RecordEvent("damage", json =>
            {
                RecordField(json, "attacker", a.id); RecordField(json, "victim", b.id); RecordField(json, "amount", amount);
                RecordField(json, "head", head); RecordField(json, "died", died); RecordField(json, "victimHp", b.hp);
                if (died) RecordField(json, "kills", a.kills);
            });
        }

        void RecordKill(Pilot a, Pilot b, bool head)
        {
            RecordEvent("kill", json =>
            {
                RecordField(json, "attacker", a.id); RecordField(json, "victim", b.id); RecordField(json, "head", head);
                RecordField(json, "kills", a.kills); RecordField(json, "deaths", b.deaths);
            });
        }

        void RecordSnapshot()
        {
            if (!BattleRecording) return;
            RecordEvent("snapshot", json =>
            {
                RecordField(json, "round", round); RecordField(json, "phase", phase.ToString());
                RecordField(json, "stage", stage); RecordField(json, "remaining", remaining); RecordPlayers(json, true);
            });
        }
    }
}
