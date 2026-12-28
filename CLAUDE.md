# AI Tools

Free Windows tools for everyday computer problems, written for people who don't code. Each tool works offline.

## Layout
| Path | What it is |
|---|---|
| `password-cleanup-tool/` | Merges browser password exports, removes duplicates, flags reused or leaked passwords. C# WinForms, .NET Framework 4.6.2, plus a single-file `browser-version/` |
| `dicom-viewer/` | Opens and measures medical scans. C# WinForms, compiled with the `csc.exe` built into Windows, no packages |
| `<tool>/README.md` | Landing page. `how-to-use/` is the picture guide, `source/` the code, `images/` the screenshots |
| `.github/workflows/` | One workflow per tool: builds and checks on push, publishes a release on a version tag |

## Build and test
DICOM Viewer, from `dicom-viewer/source` in PowerShell (create `..\bin` first):

```powershell
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /noconfig "@build.rsp"
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /noconfig "@..\tests\build.rsp"
..\bin\Tests.exe <new folder> [opening|images|damaged|windows]
```

- The test folder must not exist yet. The four groups are independent and can run at the same time in separate folders.
- `csc.exe` only supports C# 5: no `$""` strings, `?.`, `nameof` or expression-bodied members.

Password Cleanup Tool, from `password-cleanup-tool/source` (needs the .NET SDK): `dotnet build -c Release`. It has no unit tests; CI checks that the window opens.

## Releases
Pushing a tag publishes a public download, so only tag when asked. The tag must match the app version or the workflow fails.
- Password Cleanup Tool: `<Version>` in the `.csproj`, tag `password-cleanup-tool-vX.Y`.
- DICOM Viewer: `source/Theme.cs` and `source/AssemblyInfo.cs`, tag `dicom-viewer-vX.Y.Z`.
- Update README download links after the release exists. The version and SHA-256 table in `dicom-viewer/README.md` is edited by hand.

## Conventions
- Only finished tools that non-technical people can use belong here.
- READMEs use plain language, short sentences and a link to every subpage. No dead links.
- Never commit real passwords, exports or patient scans. Screenshots and tests use made-up data.
- Pin GitHub Actions to a commit SHA.
- Don't add inline comments to new code; leave existing ones alone.
