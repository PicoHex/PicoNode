using System.Diagnostics;

namespace PicoJsonRpc.Tests;

/// <summary>
/// The version rule itself, run against the REAL <c>api-surface</c> tool.
/// </summary>
/// <remarks>
/// <para>
/// Every other release-script test drives a <em>stub</em> <c>dotnet</c> that answers
/// <c>next-version</c> with a constant, so the rule's arithmetic - and, until now, whether it took
/// the branch it claimed - was not covered anywhere. That gap mattered the moment a breaking change
/// arrived that the API diff cannot see: a dropped <c>TargetFramework</c> leaves
/// <c>api/*.public.txt</c> untouched, so the rule answers <c>y</c> for a change that removes a
/// supported framework. The repair is deliberately <b>not</b> "teach the tool to detect it" (the tool
/// must not bump <c>x</c> on its own); it is an explicit human override, <c>--bump x|y</c>, and this
/// file pins both halves: the default inference is unchanged, and the override wins in either
/// direction.
/// </para>
/// <para>
/// The tool is built once (it is a tiny zero-dependency console project) and then invoked directly,
/// so this measures the shipped artefact rather than a re-implementation of it.
/// </para>
/// </remarks>
public sealed class NextVersionTests
{
    // Building the tool takes a second; one build per test run is cheaper than one per test.
    private static readonly Lazy<string?> ToolDll = new(BuildTool);

    private static string? BuildTool()
    {
        var root = ReleaseScriptProbe.FindRepositoryRoot();
        if (root is null)
            return null;

        var project = Path.Combine(root, "scripts", "api-surface", "ApiSurface.csproj");
        if (!File.Exists(project))
            return null;

        var build = Run("dotnet", ["build", project, "-c", "Release", "--nologo", "-v", "quiet"], root);
        if (build.ExitCode != 0)
            return null;

        var dll = Path.Combine(root, "scripts", "api-surface", "bin", "Release", "net11.0", "picohex-api-surface.dll");
        return File.Exists(dll) ? dll : null;
    }

    private static (int ExitCode, string Out, string Err) Run(string file, string[] args, string cwd)
    {
        var psi = new ProcessStartInfo(file)
        {
            WorkingDirectory = cwd,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in args)
            psi.ArgumentList.Add(argument);

        using var process = Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit(TimeSpan.FromMinutes(2));
        return (process.ExitCode, stdout.Trim(), stderr.Trim());
    }

    private static (int ExitCode, string Out, string Err) NextVersion(params string[] arguments)
    {
        var dll = ToolDll.Value;
        if (dll is null)
            throw new InvalidOperationException("the api-surface tool could not be built");

        var root = ReleaseScriptProbe.FindRepositoryRoot()!;
        return Run("dotnet", [dll, "next-version", .. arguments], root);
    }

    [Test]
    public async Task The_rule_takes_y_when_the_api_did_not_change()
    {
        var (exit, stdout, _) = NextVersion("--last", "v2026.6.2", "--api-changed", "false", "--year", "2026");

        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(stdout).IsEqualTo("2026.6.3");
    }

    [Test]
    public async Task The_rule_takes_x_and_resets_y_when_the_api_changed()
    {
        var (exit, stdout, _) = NextVersion("--last", "v2026.6.2", "--api-changed", "true", "--year", "2026");

        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(stdout).IsEqualTo("2026.7.0");
    }

    /// <summary>
    /// The override the TFM warning tells a human to use: the diff says "unchanged", the person says
    /// otherwise, and the tool obeys without having guessed anything.
    /// </summary>
    [Test]
    public async Task An_explicit_x_override_beats_an_unchanged_api_diff()
    {
        var (exit, stdout, _) = NextVersion(
            "--last", "v2026.6.2", "--api-changed", "false", "--year", "2026", "--bump", "x");

        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(stdout).IsEqualTo("2026.7.0");
        await Assert
            .That(stdout)
            .IsNotEqualTo("2026.6.3")
            .Because("the whole point is that a dropped TargetFramework cannot be reported by the API diff");
    }

    /// <summary>The other direction: "y" is a human statement that nothing observable moved.</summary>
    [Test]
    public async Task An_explicit_y_override_beats_a_changed_api_diff()
    {
        var (exit, stdout, _) = NextVersion(
            "--last", "v2026.6.2", "--api-changed", "true", "--year", "2026", "--bump", "y");

        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(stdout).IsEqualTo("2026.6.3");
    }

    [Test]
    public async Task An_unknown_bump_is_refused_rather_than_ignored()
    {
        var (exit, _, stderr) = NextVersion("--last", "v2026.6.2", "--bump", "z");

        await Assert.That(exit).IsEqualTo(2);
        await Assert.That(stderr).Contains("--bump expects x or y");
    }

    /// <summary>
    /// Without a last tag the rule starts the year at <c>.0.0</c>, and an override must not invent a
    /// different base for a repository that has never released.
    /// </summary>
    [Test]
    public async Task A_first_release_stays_year_0_0_whatever_the_override()
    {
        var (exit, stdout, _) = NextVersion("--api-changed", "true", "--year", "2027", "--bump", "x");

        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(stdout).IsEqualTo("2027.0.0");
    }
}
