using System.Text.Json;
using System.Text.RegularExpressions;

namespace PicoNode.Tests;

/// <summary>
/// Contract tests for repository CI/build configuration: every test project
/// must be executed by CI, no workflow step may silently lose a command to a
/// duplicate YAML key, and the SDK must not be nailed to one band (global.json
/// declares no `sdk` section, so the runner's SDK builds the net11.0 tree).
/// </summary>
public sealed class CiWorkflowTests
{
    private static string RepoRoot =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    private static string CiPath => Path.Combine(RepoRoot, ".github", "workflows", "ci.yml");

    /// <summary>
    /// The test projects under <c>tests/</c>, DERIVED from the csprojs rather than listed: a hand
    /// list is a second copy of the tree, and this one had already fallen behind —
    /// <c>PicoNode.Docs.Tests</c> was missing from it while <c>ci.yml</c> was running the suite, so
    /// the rule that was supposed to notice an unwired suite was satisfied by the copy, not by CI.
    /// A csproj is a test project when it references the test framework or says so itself.
    /// </summary>
    private static string[] TestProjects =>
        Directory
            .EnumerateFiles(Path.Combine(RepoRoot, "tests"), "*.csproj", SearchOption.AllDirectories)
            .Where(static path => IsTestProject(path))
            .Select(static path => Path.GetRelativePath(RepoRoot, path).Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static bool IsTestProject(string csprojPath)
    {
        var text = File.ReadAllText(csprojPath);

        return text.Contains("TUnit", StringComparison.Ordinal)
            || text.Contains("Microsoft.NET.Test.Sdk", StringComparison.Ordinal)
            || text.Contains("<IsTestProject>true", StringComparison.Ordinal);
    }

    [Test]
    public async Task Every_test_project_has_a_ci_step()
    {
        // Both directions: a suite with no step loses its coverage silently, and a step naming a
        // project that is not a test project is a command nobody maintains. The steps are read out
        // of ci.yml, so this compares two measurements instead of a list against a file.
        var ci = WithoutComments(File.ReadAllText(CiPath));

        var called = Regex
            .Matches(ci, @"dotnet test --project (\S+\.csproj)")
            .Select(static match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        await Assert
            .That(TestProjects.Length)
            .IsGreaterThanOrEqualTo(10)
            .Because("the walk must see every test project csproj under tests/");

        await Assert
            .That(TestProjects.Except(called, StringComparer.Ordinal).ToArray())
            .IsEmpty()
            .Because("every test project must be executed by ci.yml");

        await Assert
            .That(called.Except(TestProjects, StringComparer.Ordinal).ToArray())
            .IsEmpty()
            .Because("a ci.yml test step that names no test project is a step nobody maintains");
    }

    [Test]
    public async Task No_duplicate_keys_within_a_ci_step()
    {
        // A duplicate `run:` key silently discards the first command (YAML
        // mapping semantics) — exactly how PicoNode.Http.Tests stopped running.
        var duplicates = FindDuplicateStepKeys(File.ReadAllLines(CiPath));

        await Assert.That(duplicates.Count).IsEqualTo(0);
    }

    private static string AotScriptPath =>
        Path.Combine(RepoRoot, "scripts", "test-aot-publish.ps1");

    private static string AotVerifierProgramPath =>
        Path.Combine(RepoRoot, "tests", "PicoWeb.AotVerify", "Program.cs");

    [Test]
    public async Task Contains_call_with_string_argument_requires_an_argument_not_a_mention()
    {
        // A C# comment inside the generated here-string is yielded as a "code line";
        // only an invocation carrying a string argument proves the entry point is
        // actually called (a mere `api.RunAsync(...)` mention must not satisfy it).
        await Assert
            .That(
                ContainsCallWithStringArgument(
                    "// Also exercise the documented api.RunAsync(...) entry point",
                    "api.RunAsync"
                )
            )
            .IsFalse();
        await Assert
            .That(
                ContainsCallWithStringArgument(
                    "var t = api.RunAsync(\"http://127.0.0.1:0\", ct);",
                    "api.RunAsync"
                )
            )
            .IsTrue();
        await Assert
            .That(
                ContainsCallWithStringArgument(
                    "var t = api.RunAsync(\n        \"http://127.0.0.1:0\", ct);",
                    "api.RunAsync"
                )
            )
            .IsTrue()
            .Because("the matcher must accept a multi-line call, not only a single-line one");
    }

    [Test]
    public async Task Aot_verifier_exercises_the_runasync_entry_point()
    {
        // WebApiApp.RunAsync (and its ProcessShutdown platform events) must stay in
        // the ILC reachable set and actually run under AOT. The committed verifier
        // project publishes on every CI runner; requirement: a real call carrying a
        // string argument (a mere mention in a comment must not satisfy it).
        var program = File.ReadAllText(AotVerifierProgramPath);

        await Assert.That(ContainsCallWithStringArgument(program, "api.RunAsync")).IsTrue();
    }

    [Test]
    public async Task Aot_verifier_binds_an_ephemeral_port()
    {
        // A fixed port makes the gate fail when anything else holds it (notably a
        // second local run); the verifier binds port 0 and reads the assigned port
        // back from WebServer.LocalEndPoint (multi-line bind + ranged read-back).
        var program = File.ReadAllText(AotVerifierProgramPath);

        await Assert.That(program.Contains("9876", StringComparison.Ordinal)).IsFalse();
        await Assert
            .That(Regex.IsMatch(program, @"IPEndPoint\(\s*System\.Net\.IPAddress\.Loopback"))
            .IsTrue();
        await Assert.That(Regex.IsMatch(program, @"\.LocalEndPoint!\)\.Port")).IsTrue();
    }

    [Test]
    public async Task Code_line_filter_ignores_line_and_block_comments()
    {
        const string sample = """
            # line comment with $env:TEMP
            <# block comment with $env:TEMP
               still inside the block #>
            $x = 1
            $y = 2
            """;

        var code = string.Join('\n', CodeLines(sample));

        await Assert.That(code.Contains("$env:TEMP", StringComparison.Ordinal)).IsFalse();
        await Assert.That(code).Contains("$x = 1");
        await Assert.That(code).Contains("$y = 2");
    }

    [Test]
    public async Task Code_line_filter_does_not_let_a_line_comment_open_block_state()
    {
        // Regression: a `<#` inside a `#` line comment used to poison the state and
        // silently drop every following code line, blinding the tripwire.
        const string sample = """
            # see <# note
            $after = 1
            """;

        var code = CodeLines(sample).ToArray();

        await Assert
            .That(code.Any(static line => line.Contains("$after = 1", StringComparison.Ordinal)))
            .IsTrue();
    }

    [Test]
    public async Task Code_line_filter_strips_multiple_block_comments_on_one_line()
    {
        const string sample = """
            $x = 1 <# a #> <# b $env:TEMP #>
            """;

        var code = CodeLines(sample).ToArray();

        await Assert
            .That(code.Any(static line => line.Contains("$env:TEMP", StringComparison.Ordinal)))
            .IsFalse();
        await Assert
            .That(code.Any(static line => line.Contains("<#", StringComparison.Ordinal)))
            .IsFalse();
        await Assert
            .That(code.Any(static line => line.Contains("$x = 1", StringComparison.Ordinal)))
            .IsTrue();
    }

    [Test]
    public async Task Code_line_filter_drops_comment_only_lines()
    {
        const string sample = """
            # only a comment
            <# only a block #>
            $z = 3
            """;

        var code = CodeLines(sample).ToArray();

        await Assert.That(code.Length).IsEqualTo(1);
        await Assert.That(code[0].Trim()).IsEqualTo("$z = 3");
    }

    [Test]
    public async Task Aot_script_publishes_the_committed_verifier_project()
    {
        // The gate publishes a committed project inside the repository. A generated
        // temp project outside the tree made MSBuild resolve the referenced
        // projects' own relative references against the wrong base on macOS/Linux
        // (MSBuild MSB3202), and $env:TEMP is unset on those runners anyway.
        var script = File.ReadAllText(AotScriptPath);
        var codeLines = CodeLines(script);

        await Assert
            .That(
                codeLines.Any(static line => line.Contains("$env:TEMP", StringComparison.Ordinal))
            )
            .IsFalse();
        await Assert.That(script).Contains("tests/PicoWeb.AotVerify");
        await Assert
            .That(script.Contains("Set-Content", StringComparison.Ordinal))
            .IsFalse()
            .Because("the gate must publish the committed project, not generate one");
    }

    [Test]
    public async Task Aot_publish_script_is_wired_into_ci()
    {
        // The AOT integration script publishes PicoWeb as a native binary and
        // probes it over HTTP; without a CI step the gate silently rots (it was
        // broken from the day it was added until it was fixed).
        var ci = File.ReadAllText(CiPath);

        await Assert.That(ci).Contains("scripts/test-aot-publish.ps1");
    }

    private static string AutobahnScriptPath =>
        Path.Combine(RepoRoot, "scripts", "run-autobahn.ps1");

    [Test]
    public async Task Autobahn_gate_fails_when_the_fuzzing_client_exits_nonzero()
    {
        // The conformance gate parses the report the fuzzing client writes; when the client
        // itself dies (docker missing the image, a crash mid-run) it printed a ::error:: and then
        // carried on to the report step, which can still find a stale `index.json` and pass. An
        // advertised error that does not fail the run is not a gate: the nonzero exit has to stop
        // the script BEFORE the verdict is computed.
        var lines = CodeLines(File.ReadAllText(AutobahnScriptPath)).ToArray();

        var guard = Array.FindIndex(
            lines,
            static line => line.Contains("if ($exitCode -ne 0)", StringComparison.Ordinal)
        );

        await Assert
            .That(guard)
            .IsGreaterThanOrEqualTo(0)
            .Because("the script must still check the fuzzing client's exit code");

        var after = lines.Skip(guard).Take(6).ToArray();

        await Assert
            .That(after.Any(static line => line.Trim() == "exit 1"))
            .IsTrue()
            .Because(
                "a nonzero fuzzing-client exit must end the run with exit 1, before the report is parsed; "
                    + $"the guard block reads: {string.Join(" / ", after.Select(static line => line.Trim()))}"
            );
    }

    [Test]
    public async Task Aot_verifier_publishes_and_runs_generated_controller_endpoints()
    {
        // The gate is only evidence about GENERATED code while it still contains some.
        // Until T5.8 it contained no controller at all: every route it probed was
        // hand-written, so the emitted endpoint map — the code the reflection-free claim
        // exists for — had never been through ILC. Three pieces make that coverage real
        // and each is easy to delete by accident: a controller under Controllers/, the
        // analyzer that turns it into routes (a ProjectReference does not propagate
        // <Analyzer> items), and the call that mounts the emitted map.
        var verifierDir = Path.Combine(RepoRoot, "tests", "PicoWeb.AotVerify");

        var controllers = Directory.EnumerateFiles(
            Path.Combine(verifierDir, "Controllers"),
            "*.cs",
            SearchOption.AllDirectories
        );
        await Assert
            .That(controllers.Any())
            .IsTrue()
            .Because(
                "without a controller below Controllers/ the generator emits an empty registrar"
            );

        var csproj = File.ReadAllText(Path.Combine(verifierDir, "PicoWeb.AotVerify.csproj"));
        await Assert.That(csproj).Contains("Controllers.Gen.csproj");
        await Assert.That(csproj).Contains("OutputItemType=\"Analyzer\"");

        var program = File.ReadAllText(AotVerifierProgramPath);
        await Assert.That(program).Contains("EndpointRegistrar.RegisterAll(app)");
        await Assert.That(program).Contains("/api/aot/health");
        await Assert
            .That(File.ReadAllText(AotScriptPath))
            .Contains("warning IL")
            .Because("the publish's trim/AOT analysis is part of the gate's verdict");
    }

    /// <summary>
    /// The project path that means "this job runs the JSON-RPC suite". The rule is
    /// answered from this ONE string, matched against the workflow text <b>and</b>
    /// against the solution files, so a job that selects the suite through a
    /// <c>.slnx</c> is covered without the path ever appearing in the workflow.
    /// </summary>
    private const string RpcSuitePath = "tests/PicoJsonRpc.Tests/";

    [Test]
    public async Task Every_workflow_that_runs_the_rpc_suite_installs_node()
    {
        // PicoJsonRpc.Tests drives REAL children (`node <fixture>`), and its guard
        // answers a missing runtime with a loud skip naming the node-dependent tests
        // it loses (SkipUnlessNodeAttribute.NodeDependentTestCount - do NOT restate
        // that number here: it has drifted four times). Loud is not enough in CI: a
        // runner without node reports the same green run with a third of the suite
        // skipped - the silent coverage loss the node guard exists to prevent,
        // merely relocated from "no guard at all" to "guard plus no runtime".
        //
        // The rule is DERIVED, and it is JOB-scoped, because the first version got
        // both wrong in the direction that passes green:
        //
        //  - FILE scope credited `setup-node` in an UNRELATED job (h2spec, autobahn)
        //    to the job that runs the tests, so a test job with no runtime passed the
        //    rule on a neighbour's step. Credit has to be in the job that runs them.
        //  - PROJECT-path scope missed the other way to run the suite: `dotnet test
        //    PicoNode.slnx` runs PicoJsonRpc.Tests (PicoNode.slnx lists it) without
        //    naming it, so such a workflow was filtered out and passed green while
        //    losing the node-dependent tests. A job "runs the suite" when it invokes
        //    `dotnet test` and either names the project path or selects a solution
        //    that CONTAINS it - derived from the .slnx files, not from a list here.
        var workflowDir = Path.Combine(RepoRoot, ".github", "workflows");
        var workflows = Directory
            .EnumerateFiles(workflowDir, "*.yml")
            .Order(StringComparer.Ordinal)
            .Select(static p => (Name: Path.GetFileName(p), Text: File.ReadAllText(p)))
            .ToArray();

        await Assert
            .That(workflows.Length)
            .IsGreaterThan(0)
            .Because($"the workflow walk must see '.github/workflows/*.yml' under '{RepoRoot}'");

        // Non-vacuity, first: a workflow whose `jobs:` mapping this rule cannot read
        // would contribute no jobs and be silently excluded from every assertion
        // below, so an unreadable shape is a failure rather than a quiet pass.
        var unreadable = workflows
            .Where(static w => !JobBlocks(w.Text).Any())
            .Select(static w => w.Name)
            .ToArray();

        await Assert
            .That(unreadable)
            .IsEmpty()
            .Because("every workflow declares jobs, and each must be visible to the rule");

        var solutions = SolutionsRunningTheRpcSuite();

        await Assert
            .That(solutions)
            .IsNotEmpty()
            .Because(
                $"a solution that builds '{RpcSuitePath}' is how a workflow can run the "
                    + "suite without naming it"
            );

        var suiteJobs = workflows.SelectMany(w => SuiteJobs(w.Name, w.Text, solutions)).ToArray();

        await Assert
            .That(suiteJobs)
            .IsNotEmpty()
            .Because("at least one CI job is expected to run the JSON-RPC suite");

        var withoutNode = workflows
            .SelectMany(w => SuiteJobsWithoutNode(w.Name, w.Text, solutions))
            .ToArray();

        await Assert
            .That(withoutNode)
            .IsEmpty()
            .Because(
                "a job that runs PicoJsonRpc.Tests must install node in THAT job, otherwise "
                    + "the node-dependent tests skip in CI instead of running; offenders: "
                    + string.Join(", ", withoutNode)
            );

        // ...and the major is PINNED to a number: `latest` or `lts/*` would move the
        // runtime under the suite between runs, so a wire regression would be
        // indistinguishable from a runtime change.
        var unpinned = workflows
            .SelectMany(w => UnpinnedNodeVersions(w.Name, w.Text, solutions))
            .ToArray();

        await Assert
            .That(unpinned)
            .IsEmpty()
            .Because("the node major must be a pinned number, not `latest` or `lts/*`");
    }

    /// <summary>
    /// The permanent RED proof for the rule above: a job that runs the suite ONLY
    /// through the solution must be SEEN by the rule (so it cannot be filtered out)
    /// and must FAIL it without <c>setup-node</c> in the same job.
    /// <para>
    /// The first version of the rule failed every case here: it selected workflows by
    /// the literal project path, so <c>dotnet test PicoNode.slnx</c> - which does run
    /// the suite - was invisible, and file scope let a neighbour job's
    /// <c>setup-node</c> satisfy the check. Both directions are pinned against
    /// workflow TEXT rather than a file in the tree: a probe workflow committed to
    /// <c>.github/workflows</c> would run in CI (and a `.yml.bak` in that directory
    /// would be a fixture nobody runs), so the proof lives in the rule's own tests.
    /// </para>
    /// </summary>
    [Test]
    public async Task A_job_that_runs_the_whole_solution_needs_node_in_that_job()
    {
        string[] solutions = ["PicoNode.slnx"];

        const string solutionOnly = """
            name: probe
            on: [push]
            jobs:
              test:
                runs-on: ubuntu-latest
                steps:
                  - uses: actions/checkout@v4
                  - run: dotnet test PicoNode.slnx -c Release
            """;

        // 1. the rule SEES the job - it is not filtered out for failing to name the project
        await Assert
            .That(SuiteJobs("probe.yml", solutionOnly, solutions))
            .IsEquivalentTo(["probe.yml: test"])
            .Because("`dotnet test PicoNode.slnx` runs the suite through the solution");

        // 2. and it FAILS the rule without a runtime in the job. This calls the SAME
        //    helper the real rule aggregates over - its final assertion iterates
        //    SelectMany(w => SuiteJobsWithoutNode(w.Name, w.Text, solutions)) - so a
        //    job returned here is a job the rule reports.
        await Assert
            .That(SuiteJobsWithoutNode("probe.yml", solutionOnly, solutions))
            .IsEquivalentTo(["probe.yml: test"])
            .Because("a solution-wide test run needs node, exactly like a project-scoped one");

        // 3. positive control: the same job WITH the step passes - the rule is not
        //    "always red", which would make 1 and 2 worthless.
        const string withNode = """
            name: probe
            on: [push]
            jobs:
              test:
                runs-on: ubuntu-latest
                steps:
                  - uses: actions/checkout@v4
                  - uses: actions/setup-node@v4
                    with:
                      node-version: 24
                  - run: dotnet test PicoNode.slnx -c Release
            """;

        await Assert.That(SuiteJobsWithoutNode("probe.yml", withNode, solutions)).IsEmpty();
        await Assert.That(UnpinnedNodeVersions("probe.yml", withNode, solutions)).IsEmpty();

        // 4. JOB scope: a neighbour job's `setup-node` is not credit for the test job.
        const string neighbour = """
            name: probe
            on: [push]
            jobs:
              h2spec:
                runs-on: ubuntu-latest
                steps:
                  - uses: actions/setup-node@v4
                    with:
                      node-version: 24
                  - run: ./scripts/run-h2spec.ps1
              test:
                runs-on: ubuntu-latest
                steps:
                  - run: |
                      for p in tests/PicoNode.Tests/PicoNode.Tests.csproj \
                               tests/PicoJsonRpc.Tests/PicoJsonRpc.Tests.csproj; do
                        dotnet test --project "$p" --no-build -c Release
                      done
            """;

        await Assert
            .That(SuiteJobsWithoutNode("probe.yml", neighbour, solutions))
            .IsEquivalentTo(["probe.yml: test"])
            .Because("the runtime must be installed in the job that runs the tests");

        // 5. an unrelated job that only BUILDS the solution does not run the suite.
        const string buildOnly = """
            name: probe
            on: [push]
            jobs:
              build:
                runs-on: ubuntu-latest
                steps:
                  - run: dotnet build PicoNode.slnx -c Release
                  - run: dotnet test --project tests/PicoNode.Http.Tests/PicoNode.Http.Tests.csproj
              conformance:
                runs-on: ubuntu-latest
                steps:
                  - run: ./scripts/run-autobahn.ps1
            """;

        await Assert
            .That(SuiteJobs("probe.yml", buildOnly, solutions))
            .IsEmpty()
            .Because(
                "`dotnet build` on the solution, a non-RPC test run and a conformance job "
                    + "do not run the suite"
            );

        // 6. a prose mention in a comment is not an invocation.
        const string commentedOut = """
            name: probe
            on: [push]
            jobs:
              test:
                runs-on: ubuntu-latest
                steps:
                  # dotnet test PicoNode.slnx - the suite lives in there
                  - run: dotnet test --project tests/PicoNode.Http.Tests/PicoNode.Http.Tests.csproj
            """;

        await Assert
            .That(SuiteJobs("probe.yml", commentedOut, solutions))
            .IsEmpty()
            .Because("a commented-out command runs nothing");

        // 7. an unreadable workflow is not a silent pass: no `jobs:` mapping at all
        //    yields no jobs, which the caller turns into a failure.
        await Assert.That(JobBlocks("name: probe\non: [push]\n").Any()).IsFalse();

        // 8. ...and the real repository satisfies the rule through BOTH doors: the
        //    solution runner (release.yml/ci.yml name the projects explicitly, so the
        //    solution door is proven above) and, in ci.yml, the job that runs the RPC
        //    project by path.
        var ci = File.ReadAllText(CiPath);
        await Assert
            .That(SuiteJobs(Path.GetFileName(CiPath), ci, solutions))
            .IsNotEmpty()
            .Because("ci.yml runs the RPC project by path, so the project door must match");
    }

    /// <summary>
    /// Every <c>.slnx</c> that builds the JSON-RPC suite — derived from the solution
    /// files themselves, so renaming a project, or adding a solution that includes
    /// it, moves this set with the source of truth instead of with a list here.
    /// </summary>
    private static string[] SolutionsRunningTheRpcSuite() =>
        Directory
            .EnumerateFiles(RepoRoot, "*.slnx")
            .Where(static p => File.ReadAllText(p).Contains(RpcSuitePath, StringComparison.Ordinal))
            .Select(static p => Path.GetFileName(p))
            .Order(StringComparer.Ordinal)
            .ToArray();

    /// <summary>
    /// The jobs of <paramref name="yaml"/> as (name, body) pairs: the keys of its
    /// <c>jobs:</c> mapping, split by indentation — a job name at two spaces under
    /// <c>jobs:</c>, its body at four or more, the mapping over at the next
    /// top-level key. This is a SCOPE, not a YAML parser (the repository's workflows
    /// share one shape), so callers assert the list is never empty: a shape this
    /// cannot read must fail loudly instead of making every rule above vacuous.
    /// </summary>
    private static IEnumerable<(string Name, string Body)> JobBlocks(string yaml)
    {
        var lines = yaml.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var start = Array.FindIndex(lines, static line => line == "jobs:");

        if (start < 0)
        {
            yield break;
        }

        string? name = null;
        var body = new List<string>();

        for (var i = start + 1; i < lines.Length; i++)
        {
            var line = lines[i];
            var indent = line.Length - line.TrimStart(' ').Length;

            if (line.Length == 0)
            {
                if (name is not null)
                {
                    body.Add(line);
                }
                continue;
            }

            if (indent == 0)
            {
                break; // the `jobs:` mapping ended
            }

            if (indent == 2)
            {
                var trimmed = line.Trim();

                if (trimmed.StartsWith('#'))
                {
                    continue; // a comment between jobs is not a job
                }

                if (name is not null)
                {
                    yield return (name, string.Join('\n', body));
                    body.Clear();
                    name = null;
                }

                var colon = trimmed.IndexOf(':', StringComparison.Ordinal);
                if (colon <= 0)
                {
                    continue; // a list item under `jobs:` is not a job key
                }

                name = trimmed[..colon];
                continue;
            }

            if (name is not null)
            {
                body.Add(line);
            }
        }

        if (name is not null)
        {
            yield return (name, string.Join('\n', body));
        }
    }

    /// <summary>
    /// True when this job RUNS the JSON-RPC suite: one of its code lines invokes
    /// <c>dotnet test</c>, and the job either names the project path or selects a
    /// solution that contains it. Comment lines never count (a commented-out command,
    /// or prose naming the suite, runs nothing), and neither does <c>dotnet build</c>
    /// on a solution.
    /// </summary>
    private static bool RunsTheRpcSuite(string jobBody, IReadOnlyCollection<string> solutions)
    {
        var code = WithoutCommentLines(jobBody).ToArray();

        if (!code.Any(static line => line.Contains("dotnet test", StringComparison.Ordinal)))
        {
            return false;
        }

        // The project path is matched over the whole JOB, not one line: release.yml
        // lists its projects in a `for` loop and invokes `dotnet test --project "$p"`
        // two lines later, so the path and the command are deliberately not adjacent.
        return code.Any(static line => line.Contains(RpcSuitePath, StringComparison.Ordinal))
            || code.Any(line =>
                line.Contains("dotnet test", StringComparison.Ordinal)
                && solutions.Any(solution => line.Contains(solution, StringComparison.Ordinal))
            );
    }

    /// <summary>The jobs that run the suite, labelled <c>file: job</c>.</summary>
    private static string[] SuiteJobs(
        string workflowName,
        string yaml,
        IReadOnlyCollection<string> solutions
    ) =>
        JobBlocks(yaml)
            .Where(job => RunsTheRpcSuite(job.Body, solutions))
            .Select(job => $"{workflowName}: {job.Name}")
            .ToArray();

    /// <summary>
    /// The jobs that run the suite and do NOT install node in THAT job — the
    /// offenders the rule reports. This replaces file-scope credit, where a
    /// neighbour job's <c>setup-node</c> satisfied the check.
    /// </summary>
    private static string[] SuiteJobsWithoutNode(
        string workflowName,
        string yaml,
        IReadOnlyCollection<string> solutions
    ) =>
        JobBlocks(yaml)
            .Where(job => RunsTheRpcSuite(job.Body, solutions))
            .Where(job =>
                !WithoutCommentLines(job.Body)
                    .Any(static line =>
                        line.Contains("uses: actions/setup-node@", StringComparison.Ordinal)
                    )
            )
            .Select(job => $"{workflowName}: {job.Name}")
            .ToArray();

    /// <summary>
    /// Findings for the node MAJOR in every suite-running job: a job with no
    /// <c>node-version</c> at all pins nothing, and <c>latest</c> / <c>lts/*</c> moves
    /// the runtime under the suite between runs.
    /// </summary>
    private static string[] UnpinnedNodeVersions(
        string workflowName,
        string yaml,
        IReadOnlyCollection<string> solutions
    )
    {
        var findings = new List<string>();

        foreach (var job in JobBlocks(yaml).Where(job => RunsTheRpcSuite(job.Body, solutions)))
        {
            var versions = WithoutCommentLines(job.Body)
                .Where(static line => line.Contains("node-version:", StringComparison.Ordinal))
                .ToArray();

            if (versions.Length == 0)
            {
                findings.Add($"{workflowName}: {job.Name} declares no node-version");
                continue;
            }

            findings.AddRange(
                versions
                    .Where(static line => !Regex.IsMatch(line, @"node-version:\s*'?\d+(\.\d+)*'?"))
                    .Select(line => $"{workflowName}: {job.Name}: {line.Trim()}")
            );
        }

        return [.. findings];
    }

    [Test]
    public async Task E2e_sse_script_is_wired_into_ci()
    {
        // The Python SSE end-to-end harness must run in CI — it exercises the
        // full stack (TCP -> HTTP -> PicoWeb -> SSE) beyond unit coverage.
        var ci = File.ReadAllText(CiPath);

        await Assert.That(ci).Contains("tests/PicoNode.E2E/test_sse_streaming.py");
    }

    private static string GlobalJsonPath => Path.Combine(RepoRoot, "global.json");

    [Test]
    public async Task Global_json_does_not_pin_a_concrete_sdk()
    {
        // The rule used to be the opposite: `sdk.version` had to exist and start with "10.". That
        // pin is what made the tree single-SDK — and an SDK written down here (with the default
        // roll-forward) turns "the SDK the runner installs" into "this one band, on this one
        // machine", which is exactly how a net11.0 build came to depend on a 10.x patch band. The
        // guard therefore points the other way: NO `sdk` section at all, or — if one comes back —
        // a FLOOR that carries `rollForward: latestMajor`, so a newer installed SDK still builds.
        var globalJson = File.ReadAllText(GlobalJsonPath);
        var problem = SdkPinProblem(globalJson);

        await Assert
            .That(problem)
            .IsNull()
            .Because(
                "global.json must not nail the SDK: a pinned band is exactly what a net11.0 tree "
                    + "must not depend on"
            );

        // Non-vacuity: "no sdk section" is also satisfied by an emptied file, and global.json is
        // still where the test runner is declared. Emptying it would lose that and stay green.
        using var document = JsonDocument.Parse(globalJson);

        await Assert
            .That(
                document.RootElement.TryGetProperty("test", out var test)
                    && test.TryGetProperty("runner", out var runner)
                    && (runner.GetString()?.Length ?? 0) > 0
            )
            .IsTrue()
            .Because("global.json is not free to become empty: it declares the test runner");

        // The same rule against JSON TEXT, because the repository has no `sdk` section today: the
        // shape an `sdk` section may come back in would otherwise be an untested claim that can
        // only ever fail on somebody else's machine.
        await Assert
            .That(SdkPinProblem("""{ "test": { "runner": "Microsoft.Testing.Platform" } }"""))
            .IsNull()
            .Because("no `sdk` section is the shape the repository uses: the runner's SDK wins");

        await Assert
            .That(
                SdkPinProblem(
                    """{ "sdk": { "version": "10.0.100", "rollForward": "latestMajor" } }"""
                )
            )
            .IsNull()
            .Because(
                "a band floor plus latestMajor is a floor, not a pin: an installed SDK 11 still builds"
            );

        await Assert
            .That(SdkPinProblem("""{ "sdk": { "version": "10.0.400" } }"""))
            .IsNotNull()
            .Because(
                "a version with the default roll-forward is a pin — it is the shape that made a "
                    + "net11.0 build depend on one patch band"
            );

        await Assert
            .That(
                SdkPinProblem(
                    """{ "sdk": { "version": "10.0.417", "rollForward": "latestMajor" } }"""
                )
            )
            .IsNotNull()
            .Because(
                "latestMajor does not turn a pinned patch into a floor; a floor is a band (x.y.B00)"
            );

        await Assert
            .That(
                SdkPinProblem(
                    """{ "sdk": { "version": "10.0.100", "rollForward": "latestFeature" } }"""
                )
            )
            .IsNotNull()
            .Because(
                "latestFeature cannot reach the next major, which is the whole point of the floor"
            );
    }

    /// <summary>
    /// Why <paramref name="globalJson"/> nails the SDK, or <see langword="null"/> when it does not.
    /// Two shapes pass: no <c>sdk</c> section at all, and a FLOOR — a band-floor <c>version</c>
    /// (<c>10.0.100</c>, never the servicing build <c>10.0.417</c>) that carries
    /// <c>rollForward: latestMajor</c>, so an installed newer SDK satisfies it.
    /// </summary>
    private static string? SdkPinProblem(string globalJson)
    {
        using var document = JsonDocument.Parse(globalJson);

        if (!document.RootElement.TryGetProperty("sdk", out var sdk))
        {
            return null;
        }

        var version = sdk.TryGetProperty("version", out var declared)
            ? declared.GetString()
            : null;

        if (version is null || !IsSdkBandFloor(version))
        {
            return $"'sdk.version' must be a band floor such as 10.0.100, not '{version}'";
        }

        if (
            !sdk.TryGetProperty("rollForward", out var rollForward)
            || !string.Equals(rollForward.GetString(), "latestMajor", StringComparison.Ordinal)
        )
        {
            return "an 'sdk' section must carry \"rollForward\": \"latestMajor\"; the default is a pin";
        }

        return null;
    }

    /// <summary>
    /// True when <paramref name="version"/> is an SDK band floor: <c>major.minor.B00</c>, i.e. a
    /// three-digit patch whose last two digits are <c>00</c> (<c>10.0.100</c>, <c>10.0.400</c>). A
    /// patch inside a band (<c>10.0.417</c>) names the servicing build that happens to be installed
    /// on one machine.
    /// </summary>
    private static bool IsSdkBandFloor(string version)
    {
        var parts = version.Split('.');

        return parts.Length == 3
            && parts.All(static part => part.Length > 0 && part.All(char.IsAsciiDigit))
            && parts[2].Length == 3
            && parts[2].EndsWith("00", StringComparison.Ordinal);
    }

    /// <summary>
    /// True when <paramref name="text"/> contains an actual invocation of
    /// <paramref name="memberName"/> with a string argument — a mere mention in a
    /// comment (e.g. <c>api.RunAsync(...)</c>) does not count.
    /// </summary>
    private static bool ContainsCallWithStringArgument(string text, string memberName) =>
        Regex.IsMatch(text, Regex.Escape(memberName) + "\\(\\s*\"");

    /// <summary>
    /// Script code lines with line comments and block comments removed. This is a
    /// tripwire, not a PowerShell parser: trailing comments and quoted strings are
    /// deliberately out of scope (the contract tests only need to catch real use
    /// of forbidden constructs).
    /// </summary>
    private static IEnumerable<string> CodeLines(string script)
    {
        var inBlockComment = false;
        foreach (var line in script.Split('\n'))
        {
            var text = line;

            if (inBlockComment)
            {
                var resume = text.IndexOf("#>", StringComparison.Ordinal);
                if (resume < 0)
                {
                    continue;
                }

                text = text[(resume + 2)..];
                inBlockComment = false;
            }

            // A full-line comment is never code and must not open block-comment
            // state (a `<#` inside a `#` comment is just text).
            if (text.TrimStart().StartsWith('#'))
            {
                continue;
            }

            // Strip every block comment on the line; an unclosed one carries the
            // state over to the following lines.
            while (true)
            {
                var blockStart = text.IndexOf("<#", StringComparison.Ordinal);
                if (blockStart < 0)
                {
                    break;
                }

                var blockEnd = text.IndexOf("#>", blockStart + 2, StringComparison.Ordinal);
                if (blockEnd < 0)
                {
                    text = text[..blockStart];
                    inBlockComment = true;
                    break;
                }

                text = text[..blockStart] + text[(blockEnd + 2)..];
            }

            if (!string.IsNullOrWhiteSpace(text))
            {
                yield return text;
            }
        }
    }

    private static List<string> FindDuplicateStepKeys(string[] lines)
    {
        var duplicates = new List<string>();
        var marker = new Regex(@"^(\s*)- ");
        var keyRegex = new Regex(@"^(\s*)([A-Za-z0-9_-]+):");

        string? currentStep = null;
        var keyIndent = -1;
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);

        void FinishStep()
        {
            if (currentStep is null)
                return;

            foreach (var (key, count) in counts)
            {
                if (count > 1)
                {
                    duplicates.Add($"{currentStep}: duplicate key '{key}' ({count}x)");
                }
            }

            counts.Clear();
        }

        foreach (var line in lines)
        {
            var markerMatch = marker.Match(line);
            if (markerMatch.Success && line.TrimStart().StartsWith("- ", StringComparison.Ordinal))
            {
                FinishStep();
                currentStep = line.Trim();
                keyIndent = markerMatch.Groups[1].Length + 2;
                continue;
            }

            if (currentStep is null)
                continue;

            var keyMatch = keyRegex.Match(line);
            if (keyMatch.Success && keyMatch.Groups[1].Length == keyIndent)
            {
                var key = keyMatch.Groups[2].Value;
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
        }

        FinishStep();
        return duplicates;
    }

    [Test]
    public async Task Tracked_python_scripts_are_referenced()
    {
        // The audit found three one-shot scripts committed from a sibling project
        // (one carried a live API key). They must stay deleted, and any Python file
        // still in the tree must be wired into something that actually runs — a CI
        // workflow, a repository script or AGENTS.md — because a file nobody
        // references is exactly the kind of dead weight that hid the key.
        // Scope note: only *.py is walked, exactly as the brief scopes this task;
        // other languages are not covered by this contract test.
        string[] oneShot =
        [
            "scripts/test_compaction.py",
            "scripts/verify_demo.py",
            "tests/web_test.py",
        ];

        var resurrected = oneShot.Where(p => File.Exists(Path.Combine(RepoRoot, p))).ToArray();

        await Assert
            .That(resurrected)
            .IsEmpty()
            .Because("the one-shot scripts (and the committed key inside one) stay deleted");

        var pythonFiles = PythonFiles().ToArray();

        // Non-vacuity guard: if RepoRoot misresolved or the walk regressed, the
        // unreferenced list below would simply be empty and this test would pass
        // while proving nothing. Both paths are tracked today, so the walk must see
        // them.
        string[] mustBeVisible =
        [
            Path.Combine(RepoRoot, "scripts", "check-autobahn-report.py"),
            Path.Combine(RepoRoot, "tests", "PicoNode.E2E", "test_sse_streaming.py"),
        ];

        var notWalked = mustBeVisible
            .Where(path => !pythonFiles.Contains(path, StringComparer.Ordinal))
            .Select(path => Path.GetRelativePath(RepoRoot, path))
            .ToArray();

        await Assert
            .That(notWalked)
            .IsEmpty()
            .Because($"the Python walk must see every known script under '{RepoRoot}'");

        var corpus = string.Join(
            '\n',
            ReferenceCorpus().Select(static path => File.ReadAllText(path))
        );

        var unreferenced = pythonFiles
            .Where(path => !IsReferenced(corpus, Path.GetFileName(path)))
            .Select(path => Path.GetRelativePath(RepoRoot, path))
            .Order(StringComparer.Ordinal)
            .ToArray();

        await Assert
            .That(unreferenced)
            .IsEmpty()
            .Because("a tracked Python script must be referenced by CI, a script or AGENTS.md");
    }

    /// <summary>
    /// True when <paramref name="fileName"/> appears in <paramref name="corpus"/> as
    /// a whole name, not glued to name characters (<c>[A-Za-z0-9_.-]</c>) on either
    /// side. An ordinal substring match is not enough: <c>report.py</c> occurs inside
    /// <c>check-autobahn-report.py</c> and <c>streaming.py</c> inside
    /// <c>test_sse_streaming.py</c>, so a dead script whose name happens to be a
    /// suffix of a wired one would look referenced.
    /// </summary>
    private static bool IsReferenced(string corpus, string fileName) =>
        Regex.IsMatch(
            corpus,
            $@"(?<![\w.-]){Regex.Escape(fileName)}(?![\w.-])",
            RegexOptions.CultureInvariant
        );

    /// <summary>
    /// Live wiring a Python script may legitimately be named in: the CI workflows,
    /// the repository's PowerShell entry points and <c>AGENTS.md</c>. Plan and audit
    /// prose is deliberately out of scope — naming a file in a document does not
    /// make it live (the plans still mention the three deleted scripts).
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The repository layout is missing under <see cref="RepoRoot"/>. Filtering with
    /// <see cref="File.Exists"/> alone would silently shrink the corpus until the
    /// contract checked nothing at all.
    /// </exception>
    private static IEnumerable<string> ReferenceCorpus()
    {
        var workflows = Path.Combine(RepoRoot, ".github", "workflows");
        var scripts = Path.Combine(RepoRoot, "scripts");

        if (!Directory.Exists(workflows) || !Directory.Exists(scripts))
        {
            throw new InvalidOperationException(
                $"Repository layout not found under '{RepoRoot}': expected '.github/workflows' and 'scripts'."
            );
        }

        return Directory
            .EnumerateFiles(workflows, "*.yml")
            .Concat(Directory.EnumerateFiles(scripts, "*.ps1"))
            .Append(Path.Combine(RepoRoot, "AGENTS.md"))
            .Append(Path.Combine(scripts, "README.md"))
            .Where(File.Exists);
    }

    /// <summary>
    /// Every <c>*.py</c> file in the working tree, skipping the directories listed in
    /// <see cref="SkippedDirectories"/> (build output, VCS/harness state, installed
    /// toolchains — the checkout also keeps copies of the fixtures under <c>bin/</c>).
    /// </summary>
    private static IEnumerable<string> PythonFiles()
    {
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(RepoRoot));

        while (pending.Count > 0)
        {
            var directory = pending.Pop();

            if (SkippedDirectories.Contains(directory.Name, StringComparer.Ordinal))
            {
                continue;
            }

            foreach (var file in directory.EnumerateFiles("*.py"))
            {
                yield return file.FullName;
            }

            foreach (var child in directory.EnumerateDirectories())
            {
                pending.Push(child);
            }
        }
    }

    /// <summary>
    /// Directories that never hold repository source and would only produce
    /// unsatisfiable matches: VCS metadata (<c>.git</c>), harness/session state
    /// (<c>.superpowers</c>), locally installed toolchains and virtualenvs
    /// (<c>.venv</c>, <c>venv</c>, <c>.tools</c>, <c>node_modules</c>), editor state
    /// (<c>.idea</c>, <c>.vscode</c>, <c>.vs</c>) and build output (<c>bin</c>,
    /// <c>obj</c>, <c>TestResults</c>, <c>artifacts</c>). Matched by name, not by a
    /// leading dot: <c>.github</c> (and <c>.devcontainer</c>, <c>.config</c>) do hold
    /// repository source and must be walked.
    /// </summary>
    private static readonly string[] SkippedDirectories =
    [
        ".git",
        ".superpowers",
        ".tools",
        ".venv",
        ".idea",
        ".vscode",
        ".vs",
        "venv",
        "node_modules",
        "bin",
        "obj",
        "TestResults",
        "artifacts",
    ];
    private static string ReleasePath =>
        Path.Combine(RepoRoot, ".github", "workflows", "release.yml");

    [Test]
    public async Task Release_workflow_verifies_before_publishing()
    {
        // The tag is the release trigger, but release.yml had no test step at all
        // (AGENTS.md and release.ps1 both claimed it ran the tests), and
        // --skip-duplicate turned a re-run — or a workflow_dispatch, where the
        // version resolved to the branch name — into a green run that published
        // nothing. The gate is a `verify` job the `publish` job depends on.
        var release = File.ReadAllText(ReleasePath);
        var verify = TopLevelBlock(release, "verify");

        await Assert
            .That(verify is not null)
            .IsTrue()
            .Because("release.yml must declare a `verify:` job, not only a `publish:` job");

        var publish = TopLevelBlock(release, "publish");

        await Assert.That(publish is not null).IsTrue();
        await Assert
            .That((publish ?? string.Empty).Contains("needs: verify", StringComparison.Ordinal))
            .IsTrue()
            .Because("publish must be gated on verify, otherwise the test run is advisory");

        // `Matches(release, "dotnet test") >= 1` was satisfied by a comment, or by
        // a `dotnet test` sitting in `publish`: the call has to be inside the gate.
        await Assert
            .That(Regex.Matches(WithoutComments(verify ?? string.Empty), "dotnet test").Count >= 1)
            .IsTrue()
            .Because(
                "the verify job itself must run the test suites — a `dotnet test` anywhere else in the file proves nothing"
            );

        // Prose may name the flag — the workflow explains why it is gone — but a
        // line that actually runs must not still carry it.
        await Assert
            .That(
                WithoutCommentLines(release)
                    .Any(static line =>
                        line.Contains("--skip-duplicate", StringComparison.Ordinal)
                    )
            )
            .IsFalse()
            .Because("--skip-duplicate hides an already-published version behind a green run");
    }

    [Test]
    public async Task Release_verify_job_runs_every_test_project_and_asserts_the_version_shape()
    {
        // A gate that runs "the tests" in prose is worth nothing: the verify job
        // must execute all ten suites and reject a ref that is not a release
        // version (a dispatch used to resolve PACKAGE_VERSION to the branch name).
        // Comments are stripped first: a commented-out `grep -Eq` is not a check.
        var release = File.ReadAllText(ReleasePath);
        var verify = WithoutComments(TopLevelBlock(release, "verify") ?? string.Empty);

        // Same derived set as ci.yml: a version can never ship while a suite is red, and the
        // suites to run are the ones the tree declares, not a list kept in step by hand.
        var missing = TestProjects
            .Where(p => !verify.Contains(p, StringComparison.Ordinal))
            .ToArray();

        await Assert
            .That(missing.Length)
            .IsEqualTo(0)
            .Because(
                $"the verify job must run every test project; missing: {string.Join(", ", missing)}"
            );

        await Assert.That(verify).Contains("dotnet test");
        await Assert
            .That(verify.Contains("grep -Eq", StringComparison.Ordinal))
            .IsTrue()
            .Because("the version must be asserted against a shape, not merely echoed");
        await Assert
            .That(verify.Contains("[0-9]{4}", StringComparison.Ordinal))
            .IsTrue()
            .Because("the release version shape is <four-digit year>.<x>.<y>");
    }

    [Test]
    public async Task Release_dispatch_takes_the_version_from_an_input_not_the_branch_name()
    {
        // On workflow_dispatch GITHUB_REF_NAME is the branch (main), so
        // `PACKAGE_VERSION=${GITHUB_REF_NAME#v}` packed seven packages labelled
        // `main` — and --skip-duplicate made the no-op push look successful.
        var release = File.ReadAllText(ReleasePath);
        var dispatch = TopLevelBlock(release, "workflow_dispatch");

        await Assert.That(dispatch is not null).IsTrue();
        await Assert
            .That((dispatch ?? string.Empty).Contains("version:", StringComparison.Ordinal))
            .IsTrue()
            .Because("a dispatch carries no tag: the version must be an explicit input");

        await Assert
            .That(release.Contains("inputs.version", StringComparison.Ordinal))
            .IsTrue()
            .Because("both jobs must resolve PACKAGE_VERSION from the input before the ref");

        await Assert
            .That(release.Contains("PACKAGE_VERSION=${GITHUB_REF_NAME#v}", StringComparison.Ordinal))
            .IsFalse()
            .Because("the unguarded tag-only expression is what produced PACKAGE_VERSION=main");
    }

    [Test]
    public async Task Release_verify_job_cannot_swallow_a_failure()
    {
        // The original gate defect was a test step that did not run at all. The
        // other way to lose the gate is subtler: `continue-on-error: true` on the
        // test step, or a `|| true` on any command, keeps every other assertion
        // here green while the job can no longer fail.
        var release = File.ReadAllText(ReleasePath);
        var verify = WithoutComments(TopLevelBlock(release, "verify") ?? string.Empty);

        await Assert
            .That(verify.Contains("continue-on-error", StringComparison.Ordinal))
            .IsFalse()
            .Because("a gate step allowed to fail without failing the job is not a gate");

        await Assert
            .That(Regex.IsMatch(verify, @"\|\|\s*true\b"))
            .IsFalse()
            .Because(
                "`|| true` on a command in the gate hides the failure the gate exists to report"
            );
    }

    [Test]
    public async Task Release_api_surface_step_fails_when_it_compares_nothing()
    {
        // Drift stays a ::warning:: (bumping x is a human decision), but the step
        // used to find no DLL, iterate zero times and report success having
        // compared no assembly at all.
        var release = File.ReadAllText(ReleasePath);
        var verify = TopLevelBlock(release, "verify") ?? string.Empty;
        var step = WithoutComments(
            StepBlock(verify, "Assert the API surface still bumps x") ?? string.Empty
        );

        await Assert
            .That(step.Contains("scripts/api-surface", StringComparison.Ordinal))
            .IsTrue()
            .Because("the step must still dump the public surface");

        await Assert
            .That(step.Contains("-eq 0", StringComparison.Ordinal))
            .IsTrue()
            .Because("comparing zero assemblies must be a hard failure, not a silent pass");

        await Assert
            .That(step.Contains("exit 1", StringComparison.Ordinal))
            .IsTrue()
            .Because("a zero-assembly check that exits 0 is still advisory");
    }

    [Test]
    public async Task Release_env_writes_are_read_by_the_same_job()
    {
        // Jobs do not share $GITHUB_ENV: the version written in `verify` never
        // reached `publish`. A write nothing in the same job reads is dead code
        // that reads like a handover.
        var release = File.ReadAllText(ReleasePath);
        var write = new Regex(@"([A-Z_][A-Z0-9_]*)=[^\n]*>>\s*""?\$GITHUB_ENV");
        var dead = new List<string>();
        var writes = 0;

        foreach (var job in new[] { "verify", "publish" })
        {
            var lines = WithoutCommentLines(TopLevelBlock(release, job) ?? string.Empty).ToArray();
            var reads = lines.Where(line => !write.IsMatch(line)).ToArray();

            foreach (var line in lines.Where(line => write.IsMatch(line)))
            {
                writes++;
                var name = write.Match(line).Groups[1].Value;

                if (
                    !reads.Any(r => r.Contains($"env.{name}", StringComparison.Ordinal))
                    && !reads.Any(r => r.Contains($"${{{name}}}", StringComparison.Ordinal))
                )
                {
                    dead.Add($"{job}: {name}");
                }
            }
        }

        await Assert
            .That(writes >= 1)
            .IsTrue()
            .Because(
                "non-vacuity: `publish` writes PACKAGE_VERSION and its pack steps read it back"
            );

        await Assert
            .That(dead.Count)
            .IsEqualTo(0)
            .Because(
                $"a $GITHUB_ENV write no step in the same job reads is dead code — {string.Join(", ", dead)}"
            );
    }

    [Test]
    public async Task Release_package_assertion_derives_its_count_from_the_workflow()
    {
        // `ls packages/*.nupkg | wc -l | grep -qx 7` pinned the count to a literal
        // kept in step with the seven `dotnet pack` steps by hand; and
        // `unzip -p … | grep -q …` fails a *correct* package under `pipefail`:
        // grep -q exits at the first match, unzip takes SIGPIPE (141).
        var release = File.ReadAllText(ReleasePath);
        var publish = TopLevelBlock(release, "publish") ?? string.Empty;
        var step = WithoutComments(
            StepBlock(publish, "Assert every package was published") ?? string.Empty
        );

        await Assert
            .That(step.Contains(".github/workflows/release.yml", StringComparison.Ordinal))
            .IsTrue()
            .Because("the expected count must be derived from this workflow file, not a literal");

        await Assert
            .That(Regex.IsMatch(step, @"grep\s+-[a-zA-Z]*x[a-zA-Z]*\s+[0-9]+"))
            .IsFalse()
            .Because("a hard-coded count silently disagrees with the number of `dotnet pack` steps");

        await Assert
            .That(Regex.IsMatch(step, @"\|\s*grep\s+-q"))
            .IsFalse()
            .Because(
                "grep -q exits early, the writer dies of SIGPIPE (141) under pipefail, and a correct release goes red"
            );

        await Assert
            .That(Regex.IsMatch(step, @"unzip[^\n]*\|"))
            .IsFalse()
            .Because("the nuspec text must be captured before it is matched, never piped");

        await Assert
            .That(
                step.Contains("$actual", StringComparison.Ordinal)
                    && step.Contains("$expected", StringComparison.Ordinal)
            )
            .IsTrue()
            .Because("a count mismatch must name both numbers");
    }

    /// <summary>
    /// The lines of <paramref name="yaml"/> that are not full-line <c>#</c>
    /// comments: a comment may explain why a construct was removed, a command must
    /// not still carry it.
    /// </summary>
    private static IEnumerable<string> WithoutCommentLines(string yaml) =>
        yaml.Split('\n')
            .Select(static line => line.TrimEnd('\r'))
            .Where(static line => !line.TrimStart().StartsWith('#'));

    /// <summary>
    /// The YAML block of a top-level key — a job, or a trigger nested under
    /// <c>on:</c>: the header line plus every following line indented four or more
    /// spaces (blank lines included). <c>null</c> when the key is absent, so an
    /// assertion about a missing job fails loudly instead of matching an empty
    /// string and passing.
    /// </summary>
    private static string? TopLevelBlock(string yaml, string key)
    {
        var lines = yaml.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var start = Array.FindIndex(lines, line => line == $"  {key}:");

        if (start < 0)
        {
            return null;
        }

        var end = start + 1;
        while (
            end < lines.Length
            && (lines[end].StartsWith("    ", StringComparison.Ordinal) || lines[end].Length == 0)
        )
        {
            end++;
        }

        return string.Join('\n', lines[start..end]).TrimEnd();
    }

    /// <summary>
    /// <paramref name="yaml"/> with its full-line <c>#</c> comments dropped: a
    /// commented-out command must not satisfy a shape assertion.
    /// </summary>
    private static string WithoutComments(string yaml) =>
        string.Join('\n', WithoutCommentLines(yaml));

    /// <summary>
    /// The block of the step named <paramref name="stepName"/> inside a job block
    /// — its <c>- name:</c> line plus every following line up to the next step —
    /// or <c>null</c> when the job declares no such step, so an assertion about a
    /// missing step fails loudly instead of matching an empty string.
    /// </summary>
    private static string? StepBlock(string job, string stepName)
    {
        var lines = job.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var start = Array.FindIndex(lines, line => line == $"      - name: {stepName}");

        if (start < 0)
        {
            return null;
        }

        var end = start + 1;
        while (end < lines.Length && !lines[end].StartsWith("      - ", StringComparison.Ordinal))
        {
            end++;
        }

        return string.Join('\n', lines[start..end]).TrimEnd();
    }

    [Test]
    public async Task Release_gate_runs_the_aot_verification()
    {
        // `verify` is the job `publish` needs, and it ran restore + build + every suite - none of
        // which asks ILC anything. v2026.7.0 was therefore tagged and published while `ci` was red on
        // all five RIDs: the AOT gate named a reflection path inside PicoDI and the gate that decides
        // whether packages ship never looked. A publish gate missing the failing check is the same
        // defect as a gate that cannot fail - both report success having asked nothing.
        var release = WithoutComments(File.ReadAllText(ReleasePath));
        var verify = WithoutComments(TopLevelBlock(release, "verify") ?? string.Empty);

        await Assert
            .That(verify)
            .IsNotEmpty()
            .Because("release.yml must keep a verify job - it is what `publish` needs");

        await Assert
            .That(verify)
            .Contains("test-aot-publish.ps1")
            .Because("the job that gates the publish must run the AOT verification ci.yml runs");
    }

    [Test]
    public async Task Ci_runs_on_a_schedule()
    {
        // Every first-party version is a floating band, so an upstream patch moves the graph with no
        // commit here - R9 calls that "the mechanism working, not a diff to approve". PicoDI 2026.11.3
        // moved inside `2026.11.*` on 2026-12-08 and dropped net10.0; from that moment this repository
        // could not build its net10.0 target and nothing noticed, because ci.yml ran only on push and
        // pull_request. A schedule is what makes "main is red" observable without somebody happening
        // to push.
        var ci = WithoutComments(File.ReadAllText(CiPath));

        await Assert.That(ci).Contains("schedule:").Because("a band motion is invisible to a push-only trigger");
        await Assert.That(ci).Contains("cron:").Because("a schedule with no cron entry never runs");
    }
}
