# Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

## What gets signed

Only `BetterRedragonKing4KPro.exe` attached to a GitHub release. Every release build runs in GitHub Actions ([build.yml](.github/workflows/build.yml)) from the tagged commit in this repository, with no manual steps between the source and the signed file. Each release also ships a `.sha256` file for the signed exe.

The Microsoft Store edition is a separate MSIX package, signed by Microsoft when it passes Store certification.

## Team roles

- Committers and reviewers: [rpradocamargo](https://github.com/rpradocamargo)
- Approvers (approve each signing request): [rpradocamargo](https://github.com/rpradocamargo)

Outside contributions go through pull requests and are reviewed before they are merged. Everyone with write access uses multi-factor authentication on GitHub and SignPath.

## Privacy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

The app talks only to the mouse over USB HID. It has no network code: no telemetry, no update check, no accounts. Its settings live in `%APPDATA%\BetterRedragonKing4KPro\settings.ini` and in the mouse's own memory. The only links that open a browser are the GitHub and donation buttons, and only when you click them.
