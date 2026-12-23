using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace DSU;

/// <summary>
/// Runs as "DSU.exe --worker job.json" with admin rights (one UAC prompt per batch).
/// Writes progress as JSON lines that the main window reads.
/// </summary>
public static class Worker
{
    public static int Run(string jobPath)
    {
        Job? job = null;
        try { job = JsonSerializer.Deserialize<Job>(File.ReadAllText(jobPath)); } catch { }
        if (job == null || string.IsNullOrEmpty(job.ProgressFile)) return 2;

        var gate = new object();
        void Write(JobEvent e)
        {
            lock (gate)
            {
                try
                {
                    using var fs = new FileStream(job.ProgressFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(e) + "\n");
                    fs.Write(bytes, 0, bytes.Length);
                }
                catch { }
            }
        }

        try
        {
            Updater.RunAsync(job.Items, Write, job.DeleteShortcuts, stopBeforeNext: () => File.Exists(job.ProgressFile + ".stop")).GetAwaiter().GetResult();
            return 0;
        }
        catch
        {
            // Items already finished keep their result: the window ignores a second one.
            foreach (var item in job.Items)
                Write(new JobEvent { Id = item.Id, State = UpdState.Failed, What = "x_worker" });
            Write(new JobEvent { JobDone = true });
            return 1;
        }
    }

    /// <summary>Starts the elevated worker. Returns null if the user declined the UAC prompt.</summary>
    public static Process? StartElevated(Job job, string jobFile)
    {
        File.WriteAllText(jobFile, JsonSerializer.Serialize(job));
        var psi = new ProcessStartInfo(Environment.ProcessPath!, $"--worker \"{jobFile}\"")
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        try { return Process.Start(psi); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return null; }
    }
}
