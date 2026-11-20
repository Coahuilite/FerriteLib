using System;
using System.Diagnostics;
using System.IO;

namespace FerriteLib.UiKit.Tests;

// Existing fixture assertions still observe the same path appearing, disappearing and returning.
// Only its location and retirement change; an absent path never requires destroying its bytes.
internal static class VerificationFixture
{
    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
             directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "scripts", "retire-verification-fixture.ps1")))
                return directory.FullName;
        }
        throw new InvalidOperationException("Cannot locate the verification fixture owner.");
    }

    internal static string NewPath(string prefix, string suffix = "")
    {
        string root = Environment.GetEnvironmentVariable("FERRITE_FIXTURE_ROOT") ?? Path.Combine(RepositoryRoot(), "dist", "fixtures");
        Directory.CreateDirectory(root);
        return Path.Combine(root, prefix + Guid.NewGuid().ToString("N") + suffix);
    }

    internal static void Retire(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        string script = Path.Combine(RepositoryRoot(), "scripts", "retire-verification-fixture.ps1");
        using Process shell = Process.Start(new ProcessStartInfo(
            "pwsh", "-NoProfile -NonInteractive -File \"" + script + "\" -LiteralPath \"" + path + "\"")
        { UseShellExecute = false }) ?? throw new InvalidOperationException("Could not start pwsh for fixture retirement.");
        shell.WaitForExit();
        if (shell.ExitCode != 0)
            throw new InvalidOperationException("Fixture retirement failed (exit " + shell.ExitCode + "): " + path);
    }
}
