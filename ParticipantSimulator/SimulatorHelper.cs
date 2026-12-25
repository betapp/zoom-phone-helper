using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;

namespace ZoomHelper
{
    // This file replaces the production process filter only in the two simulator clients.
    // Keep a handle to the child. Never attach by process name or a supplied PID.
    internal sealed class ZoomProcessFilter
    {
        private static readonly object Gate = new object();
        private static Process simulator;

        internal bool IsRunning()
        {
            lock (Gate) return simulator != null && !simulator.HasExited;
        }

        internal bool Matches(uint id)
        {
            lock (Gate) return simulator != null && id == simulator.Id && !simulator.HasExited;
        }

        internal static Process Start(string arguments)
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ParticipantSimulator.exe");
            lock (Gate)
                return simulator = Process.Start(new ProcessStartInfo(path, "--isolated " + arguments) { UseShellExecute = false });
        }

        internal static void Stop()
        {
            Process child;
            lock (Gate)
            {
                child = simulator;
                simulator = null;
            }
            if (child == null) return;
            using (child)
            {
                if (!child.HasExited)
                {
                    child.CloseMainWindow();
                    if (!child.WaitForExit(3000)) child.Kill();
                }
            }
        }
    }

    internal static class SimulatorHelper
    {
        [STAThread]
        private static void Main(string[] args)
        {
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Simulation");
            Directory.CreateDirectory(folder);
            var store = new ContactStore(folder);
            if (store.Profiles().Count == 0)
                store.Create("Simulation", new ProfileSettings(new List<Contact>
                {
                    new Contact("9025", "Testkontakt"),
                    new Contact("1001", "Sam Winter"),
                    new Contact("0007", "Mia Sommer")
                }, 490, 650) { Language = args.Contains("--english") ? "en" : "de", Autopilot = false });

            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            Localize.SetLanguage("en", app.Resources);
            app.Resources.MergedDictionaries.Add(Program.Load<ResourceDictionary>("Theme.xaml"));
            var main = new DirectoryWindow(store);
            // Do not run the updater or offer installation over the local test client.
            ((FrameworkElement)main.Window.FindName("AppMenuButton")).Visibility = Visibility.Collapsed;
            var title = DependencyPropertyDescriptor.FromProperty(Window.TitleProperty, typeof(Window));
            EventHandler markTestBuild = delegate { main.Window.Title = Localize.Format("AppTitle", typeof(SimulatorHelper).Name); };
            title.AddValueChanged(main.Window, markTestBuild);
            main.Window.Closed += delegate { title.RemoveValueChanged(main.Window, markTestBuild); };
            markTestBuild(null, EventArgs.Empty);
            main.Window.Loaded += delegate { main.Start(folder); };
            var area = SystemParameters.WorkArea;
            main.Window.WindowStartupLocation = WindowStartupLocation.Manual;
            main.Window.Left = area.Left + Math.Max(0, (area.Width - 1114) / 2);
            main.Window.Top = area.Top + Math.Max(0, (area.Height - 650) / 2);
            app.MainWindow = main.Window;
            try
            {
                ZoomProcessFilter.Start("--paired " + string.Join(" ", args.Where(arg => arg == "--english" || arg == "--item-container")));
                app.Run(main.Window);
            }
            finally { ZoomProcessFilter.Stop(); }
        }
    }
}
