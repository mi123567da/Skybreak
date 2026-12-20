using System;
using System.IO;
using System.Text;

namespace Skybreak
{
    // The record is deliberately line-oriented. A damaged final line does not
    // hide the earlier events from the offline inspector.
    internal sealed class BattleRecordFile : IDisposable
    {
        StreamWriter writer;

        public string Path { get; private set; }
        public int EventCount { get; private set; }
        public bool IsOpen => writer != null;

        public void Open(string path, string header)
        {
            if (writer != null) throw new InvalidOperationException("Record is already open.");
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Record path is empty.", nameof(path));
            string directory = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read,
                16 * 1024, FileOptions.SequentialScan);
            try
            {
                writer = new StreamWriter(stream, new UTF8Encoding(false));
                Path = path;
                writer.WriteLine(header);
                writer.Flush();
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        public void Append(string line)
        {
            if (writer == null) throw new InvalidOperationException("Record is closed.");
            if (string.IsNullOrWhiteSpace(line)) throw new ArgumentException("Record line is empty.", nameof(line));
            writer.WriteLine(line);
            writer.Flush();
            EventCount++;
        }

        public void Close(string footer)
        {
            if (writer == null) return;
            try
            {
                if (!string.IsNullOrWhiteSpace(footer))
                {
                    writer.WriteLine(footer);
                    writer.Flush();
                }
            }
            finally
            {
                writer.Dispose();
                writer = null;
            }
        }

        public void Dispose() => Close(null);
    }

    internal static class BattleRecordJson
    {
        public static string Quote(string value)
        {
            var result = new StringBuilder((value?.Length ?? 0) + 2);
            result.Append('"');
            foreach (char c in value ?? string.Empty)
            {
                switch (c)
                {
                    case '"': result.Append("\\\""); break;
                    case '\\': result.Append("\\\\"); break;
                    case '\b': result.Append("\\b"); break;
                    case '\f': result.Append("\\f"); break;
                    case '\n': result.Append("\\n"); break;
                    case '\r': result.Append("\\r"); break;
                    case '\t': result.Append("\\t"); break;
                    default:
                        if (c < ' ')
                            result.Append("\\u").Append(((int)c).ToString("x4"));
                        else
                            result.Append(c);
                        break;
                }
            }
            return result.Append('"').ToString();
        }
    }
}
