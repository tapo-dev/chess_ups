using System;
using System.IO;
using UnityEngine;

/// <summary>
/// The client's log: every line goes to the Console and, with a timestamp, to client.log
/// in Application.persistentDataPath. Main thread only.
/// </summary>
public static class Log {
    static StreamWriter file;
    static bool fileFailed;

    public static string FilePath => Path.Combine(Application.persistentDataPath, "client.log");

    public static void Info(string text) {
        Debug.Log(text);
        Write("INFO ", text);
    }

    public static void Warning(string text) {
        Debug.LogWarning(text);
        Write("WARN ", text);
    }

    public static void Error(string text) {
        Debug.LogError(text);
        Write("ERROR", text);
    }

    static void Write(string level, string text) {
        if (fileFailed)
            return;
        try {
            if (file == null) {
                file = new StreamWriter(FilePath, true) { AutoFlush = true }; // append, every line written at once
                file.WriteLine("---- client started " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ----");
                Debug.Log("Log file: " + FilePath);
            }
            file.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + level + " " + text);
        } catch (Exception e) {
            fileFailed = true; // the game goes on without the file
            Debug.LogWarning("Cannot write the log file: " + e.Message);
        }
    }
}
