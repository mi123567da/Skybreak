using System;
using System.IO;
using Skybreak;

internal static class RecordCases
{
    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static int Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "skybreak-record-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(root, "sample.skylog");
        try
        {
            var quoted = BattleRecordJson.Quote("pilot\"\n\t");
            Check(quoted == "\"pilot\\\"\\n\\t\"", "JSON string escaping changed");
            var file = new BattleRecordFile();
            file.Open(path, "{\"type\":\"header\"}");
            file.Append("{\"type\":\"snapshot\",\"t\":0.04}");
            Check(file.EventCount == 1 && file.IsOpen, "record event was not counted");
            file.Close("{\"type\":\"footer\",\"events\":1}");
            string[] lines = File.ReadAllLines(path);
            Check(lines.Length == 3, "record did not preserve header, event and footer");
            Check(lines[0].Contains("header") && lines[2].Contains("footer"), "record markers missing");
            Console.WriteLine("RECORD CASES PASS 3 lines, escaped JSON and flushed footer");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
