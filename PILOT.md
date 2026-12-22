# PILOT.md

What a plane can and cannot do in this repo. The node quotes this page whole into the planner, worker and reviewer
briefs, so it stays short. `CLAUDE.md` holds the architecture and the constraints learned the hard way; this page holds
only what a flight needs to plan, build, check and land.

## Flight code

This repo's flights are coded `WEB` and the issue number: the flight on issue 25 is `WEB25`, on branch `flight/web25`.
A further flight on the same issue takes a letter, a to e (`WEB25a`).

## What a plane can and cannot do

- A plane is a git worktree at `<repo>/.claude/worktrees/<code>` on `flight/<code>`. Work and commit only there. Do not
  push, open a PR or merge; the controller lands the flight. Leave nothing uncommitted, and put scratch output
  outside the plane.
- Sibling clones are not yours, and a plane cannot see them. `UseLocalDirLib` looks for `DIR.Lib` at `..\..\..` from the
  project, which from a plane is `.claude/worktrees/`, where none lives. So a plane restores the pinned packages of
  `src/Directory.Packages.props`, as CI does. A change `DIR.Lib` must make is its own flight there:
  `pilot follow-up SharpAstro/DIR.Lib --title ...`, never `gh issue create`.
- Its consumers (`tianwen`, `chess`) cannot be built from a plane: a change's effect on one is named in the leg's
  report, not checked.
- **No browser is reachable from a plane, and nothing here draws a pixel in a test.** The tests read the command stream
  through `FakeWebGlBridge`; the JavaScript under `wwwroot/` and the shaders run only in a browser. A leg that changes
  them says in its report what a person must look at, in which page, and never says it "renders correctly".
- Never wait with a job that sleeps or polls: use `pilot leg wait --for-file <path>` and end the turn. Long builds
  and test runs go through `pilot run -- <command>`. The machine is shared, so a job may wait its turn first.

## Build and check

Always `-c Release`, as CI does. Run from the repo root.

```bash
dotnet build WebGl.Renderer.slnx -c Release
dotnet test src/WebGl.Renderer.Tests -c Release --no-build
```

- Tests are xunit.v3 with Shouldly on the VSTest runner; narrow with `--filter "FullyQualifiedName~..."`.
- `Opcode.cs` and `wwwroot/webgl-renderer.js` are two halves of one wire protocol: an opcode, a record's layout or
  `WebGlPipelines.FloatsPerVertex` changes on both sides in the same commit.
- Shader bodies stay byte-identical to `SdlVulkan.Renderer`'s `VkPipelineSet.cs`. A shader fix belongs there first, and
  the Y flip lives in the JavaScript projection matrix, never in a shader. Shader sources are ASCII only.
- The glyph atlas stays `framesInFlight: 1, synchronousRasterize: true`: browser WebAssembly has no real thread pool. A
  span passed to the bridge is read during the call and never kept.
- The test project carries its own package versions in its `.csproj`; everything else is in
  `src/Directory.Packages.props`. Every SharpAstro codec package stays on one major.

## Compatibility and release

- **Merging to `main` publishes** `SharpAstro.WebGl` to nuget.org. There is no preview package here, so a consumer waits
  for the release.
- Consumers compile against the published package, so a binary break is a real break even when every caller still
  compiles.
- A flight that adds API bumps `VersionMajorMinor` in `src/Directory.Build.props` (additive is a minor, a break is a
  major) and adds its `## Major.Minor` section to `CHANGELOG.md` in the same commit. Nothing derived from that number is
  hand-edited, and no `.csproj` declares a `VersionPrefix`.

## How a flight merges

- main has no merge queue, but its ruleset requires **linear history** and refuses force pushes, so a PR lands by
  squash or rebase, never as a merge commit. Take main by a merge (`git fetch origin`, `git merge origin/main`), never
  a rebase, and never push with `--force`. A merge that resolved a conflict cannot be rebased onto main; say so in the
  leg's report, so the PR lands squashed.
- Keep a flight's commits few and each one whole.

## Writing

No em-dashes, and no `--` in their place: a full stop, a comma, a semicolon or parentheses. This holds for prose,
comments and commit messages. Keep existing comments unless they are outdated or wrong.
