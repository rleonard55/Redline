global using System;
global using System.Collections.Generic;
global using System.Threading;
global using System.Threading.Tasks;
global using System.Linq;
global using System.Net.Http;
namespace Redline;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] is "--grammar")
        {
            try { return Worker.Serve(args[0], args[1]).GetAwaiter().GetResult(); }
            catch { return 2; }
        }
        const string signalName = @"Local\Redline.App.Exit";
        if (args is ["--exit"])
        {
            if (EventWaitHandle.TryOpenExisting(signalName, out var signal))
            {
                using (signal) signal.Set();
                if (Mutex.TryOpenExisting(@"Local\Redline.App.SingleInstance", out var alive))
                    using (alive)
                    {
                        try { if (!alive.WaitOne(9000)) return 1; alive.ReleaseMutex(); }
                        catch (AbandonedMutexException) { }
                    }
            }
            return 0;
        }
        if (args.Length != 0) return 1;
        using var single = new Mutex(true, @"Local\Redline.App.SingleInstance", out bool started);
        if (!started) return 0;
        try
        {
            var app = new Desktop(); app.InitializeComponent();
            using var exit = new EventWaitHandle(false, EventResetMode.AutoReset, signalName);
            var listener = ThreadPool.RegisterWaitForSingleObject(exit, (_, _) => app.Dispatcher.InvokeAsync(() => app.Shutdown()), null, -1, true);
            try
            {
                using var host = new Tray();
                return app.Run();
            }
            finally { listener.Unregister(null); }
        }
        catch
        {
            MessageBox.Show("Unable to start Redline. Checking is disabled. Verify the settings file and Windows accessibility permissions.", "Redline");
            return 1;
        }
        finally { single.ReleaseMutex(); }
    }
}

