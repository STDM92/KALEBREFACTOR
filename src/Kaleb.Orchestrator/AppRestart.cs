using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;

using KALEB.UI.Wpf.Abstractions;

namespace KALEB.Orchestrator;

public sealed class AppRestartService : IAppRestartService
{
    public void Restart()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe))
            throw new InvalidOperationException("Konnte ProcessPath nicht ermitteln.");

        var args = Environment.GetCommandLineArgs().Skip(1);
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = true,
            Arguments = string.Join(" ", args.Select(QuoteIfNeeded))
        };

        Process.Start(psi);

        // sauber beenden (WPF)
        Application.Current.Shutdown();
    }

    private static string QuoteIfNeeded(string s)
        => s.Contains(' ') ? $"\"{s.Replace("\"", "\\\"")}\"" : s;
}
