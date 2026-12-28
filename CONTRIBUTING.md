# Contributing

Thanks for your interest in Wintainium!

This is a personal project that I'm sharing as-is, for people to clone, fork and tinker with. I actively maintain it for my own use, without support for others, which means:

- **Issues are my own backlog.** They're turned on so I can plan and track work I do with Claude; the issue forms are written for that. I'm not taking feature requests from others, with one exception: suggestions for apps to add to **Get apps** are welcome through the [Recognize an app](https://github.com/Ay1man2/Wintainium/issues/new?template=3-known-app.yml) form.
- **Pull requests aren't accepted.** I'm not taking code contributions.
- **Forks are welcome.** Make it your own: add release sources, change the window, adapt it to your setup. You don't need to ask.
- **No support or update schedule.** I update it when it's useful for my own setup.
- **Security problems are the exception.** Please report them privately, as described in [SECURITY.md](SECURITY.md), not in a public issue.

## If you fork it

- Run `dotnet test Wintainium.sln` after changes. The tests cover status detection, every release source, downloads, checksums, Add app and the self-install, and run on Windows, Linux and macOS (a few only on Windows). The project builds with warnings as errors.
- `dotnet run --project tests/Wintainium.WindowTest -- <Wintainium.exe>` opens a published exe with made-up apps, clicks through its window and saves screenshots in `window-test`. It needs a Windows desktop and moves the mouse, so leave the PC alone for the few seconds it runs. GitHub Actions runs it on every build.
- Wintainium is GPL-3.0. If you share a modified version, keep it under the GPL-3.0 and keep the license and copyright notices.
- Please give your fork its own name or make clear it's a fork, so people know which version they're running.
