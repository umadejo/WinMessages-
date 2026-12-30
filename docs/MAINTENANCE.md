# Maintaining WinMessages

What has to be done, and how often, for WinMessages to keep working and stay secure. It is for whoever maintains the program. [En español](MANTENIMIENTO.md).

## Why it is needed

- **The `.exe` files carry .NET inside.** That is why nothing has to be installed, but it is also why Windows Update doesn't fix that .NET: every security fix from Microsoft requires releasing another version.
- **Windows changes.** Some data comes from functions that Microsoft doesn't document and can change in any update.
- **The program doesn't announce new versions on its own.** It only looks when someone clicks **Look for a new version**, and versions before 3.47.0 don't have that button.

## Calendar

| When | What | What is released |
|---|---|---|
| Every month, on the Wednesday after the second Tuesday | Run `tools\Test-Maintenance.ps1`. Microsoft releases its fixes on that Tuesday | A patch, if there is a security fix |
| Every three months | Full review: see below | A patch, even if only for .NET |
| With each yearly version of Windows | Check again everything that isn't documented | A patch, if something fails |
| Every November | Look at .NET support and decide whether to change branch | A minor version, if it changes |
| When someone reports a bug | According to its severity, in the next table | A patch |

## What gets fixed first

| Severity | Example | Guideline |
|---|---|---|
| Urgent | A security flaw that affects WinMessages, or something that deletes or changes what it shouldn't | As soon as it is confirmed. Meanwhile, a notice goes on the download page |
| High | It doesn't open, closes by itself or shows wrong data | One week |
| Normal | A feature that fails on some computers | With the monthly review |
| Low | Wording, appearance | With the next version |

Only the latest version is maintained: fixes aren't carried back to earlier ones.

## The monthly review

```powershell
powershell -ExecutionPolicy Bypass -File tools\Test-Maintenance.ps1
```

It takes less than a minute, changes nothing and ends by saying what is pending. Its output is in Spanish:

| If this is pending | What to do |
|---|---|
| The SDK includes an old .NET | Install the new .NET 10 SDK and release a patch |
| `LICENCIAS.txt` mentions another .NET | Change the versions and copy `THIRD-PARTY-NOTICES.TXT` from the new package |
| The published copy carries an old .NET | Release a patch |
| A package with security flaws | Update it and release a patch |
| A package with a new patch | Update it; that alone doesn't call for a release |
| Another Windows build | Do the check below and change `$testedBuild` in the script |
| The documents don't give the same version | Correct them |
| The `publish` folder carries another version | Finish releasing the version that is in the code |
| The signature doesn't match | Run `New-Release.ps1` again. If nobody touched the folder, first find out what changed |

## The full review

1. Open every tab with the published `.exe`, in light and dark, in Spanish and English.
2. Measure start-up, memory and processor, and compare them with the figures on record.
3. Check that the manufacturers' and Microsoft's pages are still there.
4. Read the whole guide against the program and redo the images that have changed, with made-up data.
5. Try what requires accepting the Windows permission: firewall, live processes, cache, files being written to, antivirus and network card.

**What depends on undocumented functions**, and must be checked after each yearly version of Windows: the paging reads, who uses the cache, the list of references in Processes and the headers of system dumps. If a figure stops adding up, the program has to say “Not available”, never show a doubtful number.

## Version numbers

- **Patch** (3.46.**1**): fixes and a new .NET. The way it is used doesn't change.
- **Minor** (3.**47**.0): new features, or features that move.
- **Major** (**4**.0.0): it stops working on some Windows, or doesn't read what earlier versions saved.

A new version always reads the recordings of earlier ones for as long as their 30 days last. If it adds data, the old days say that it wasn't recorded.

## Documentation

It goes with the change, not after it. A feature isn't finished until it is documented in both languages:

| Files | For whom | When they change |
|---|---|---|
| `README.md` and `README.en.md` | People who use the program and know about computers | With each feature |
| `docs/guia.html` and `docs/guide.html`, and their PDFs | People who don't know about computers | With each feature |
| `docs/LEEME.txt` and `docs/README.txt` | Whoever receives the ZIP | If the requirements, the connections or the tabs change |
| `docs/CAMBIOS.md` and `docs/CHANGELOG.md` | Whoever wonders whether to update | With each version |
| `docs/LICENCIAS.txt` | Everyone | If .NET or a package changes |
| `docs/MANTENIMIENTO.md` and `docs/MAINTENANCE.md` | Whoever maintains the program | If this way of working changes |

The tests fail if a translation is missing a text, a section or an image.

## Releasing a version

1. Change the version in both `.csproj` files, the READMEs, the guides and the two change logs.
2. Run all the tests, in 64 and 32 bits, and the ones that read this computer.
3. Publish the four `.exe` files, open their tabs and scan them with Microsoft Defender.
4. Create the PDFs and, last of all, run `tools\New-Release.ps1`, which signs and creates the ZIPs. Any later change means running it again.
5. Check both ZIPs with `winmessages --verify`, preferably using the **previous** version of the program.
6. Upload them to the releases page with what's new in both languages, download them from there and check that they are identical.

**If a release goes wrong**, it is marked as a pre-release on the releases page, so that the previous one is recommended again, and the fix is released under another number. The files of a published version are never changed.

**The Look for a new version button** reads the one that GitHub marks as the latest, and expects it to be called `v` and three numbers, such as `v3.47.0`. If the repository is renamed or stops being public, it will stop working in the copies already handed out.

**The signing key** exists only in the Windows account of whoever created it and can't be copied. If that account is lost, another key has to be created, and old copies will say that the new ones aren't authentic: that would have to be announced on the releases page.

## Until when

| Part | Date | What to do |
|---|---|---|
| .NET 10 | Supported until 14 November 2028 | Move to .NET 12, which will also have long support, once it has been out for a few months. It is expected in November 2027 |
| .NET 11 | Short support | Don't use it |
| Windows 10 | No longer in general support from Microsoft | Kept for as long as .NET still opens on it. Dropping it would be a major version |
| 32-bit Windows | Only exists in Windows 10 | It will be dropped together with Windows 10 |

## How to find out about a new version

With the **Look for a new version** button, at the bottom of the window, since 3.47.0. They are all on the [releases page](https://github.com/umadejo/WinMessages-/releases). With a GitHub account, **Watch**, **Custom** and **Releases** sends an email for each one. Without an account, any news reader works, with the address `https://github.com/umadejo/WinMessages-/releases.atom`.
