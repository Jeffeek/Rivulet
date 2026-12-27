# ReSharper Code Analysis Workflow

The `.github/workflows/resharper-analysis.yml` workflow runs JetBrains ReSharper InspectCode to catch code quality issues in pull requests.

## When It Runs

- On every pull request that targets `master` or `release/**`
- Manually, from the Actions tab (`workflow_dispatch`)

A new push to the same pull request cancels the run in progress. A run times out after 15 minutes.

## What It Does

1. Sets up .NET, restores NuGet packages and builds `Rivulet.slnx` in Release (`.github/actions/dotnet-setup`).
2. Runs InspectCode on the solution, C# and XAML included, with solution-wide analysis, through the [`muno92/resharper_inspectcode`](https://github.com/muno92/resharper_inspectcode) action.
3. Reports each issue as an annotation on the workflow run and in the pull request's changed files.

**The job fails if there is any issue of severity WARNING or ERROR.** Suggestions and hints are not reported.

These paths are excluded: `**/obj/**`, `**/bin/**`, `**/TestResults/**` and `**/tests/**`.

## Running It Locally

The ReSharper command line tools are pinned in `.config/dotnet-tools.json`. From the repository root, in Bash or PowerShell:

```bash
dotnet tool restore
dotnet build Rivulet.slnx -c Release
dotnet jb inspectcode Rivulet.slnx --no-build --swea --severity=WARNING --format=Xml --output=resharper-report.xml "--properties:Configuration=Release" "--exclude=**/obj/**;**/bin/**;**/TestResults/**;**/tests/**"
```

Issues are listed in `resharper-report.xml`. Don't commit this file.

## Updating the ReSharper Version

The version is set in two places, which must match:

1. `version` in `.github/workflows/resharper-analysis.yml`
2. `jetbrains.resharper.globaltools` in `.config/dotnet-tools.json`

Dependabot updates only the second one. When it opens a pull request, update the workflow in the same pull request.

## Handling Issues

Fix the issue where you can. If it is a false positive or doesn't apply:

- **One place:** add a `// ReSharper disable once <IssueType>` comment above the code.
- **A folder:** set `resharper_<issue_type>_highlighting = none` in an `.editorconfig` in that folder. For example, `src/Rivulet.Lab/.editorconfig` turns off `MemberCanBeInternal`, because the Lab is an application and not a library.
- **The whole solution:** change the severity in the root `.editorconfig`.

## Troubleshooting

- **CI and local results differ:** check that the two versions above match. An outdated version can report false errors. For example, 2025.3.3 reported hundreds of `Xaml.InvalidType` errors on valid Avalonia bindings.
- **The tool fails to install:** check that the version exists on [NuGet](https://www.nuget.org/packages/JetBrains.ReSharper.GlobalTools).

## Further Reading

- [InspectCode command line tool](https://www.jetbrains.com/help/resharper/InspectCode.html)
- [ReSharper code inspections](https://www.jetbrains.com/help/resharper/Code_Analysis__Index.html)
