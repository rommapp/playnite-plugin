<!-- trunk-ignore-all(markdownlint/MD033) -->
<!-- trunk-ignore(markdownlint/MD041) -->
<div align="center">

  <img src=".github/resources/isotipo.png" height="180px" width="auto" alt="romm-muos logo">
    <h3 style="font-size: 25px;">
    A beautiful, powerful, RomM plugin for Playnite.
  </h3>

<br>

[![license-badge-img]][license-badge]
[![release-badge-img]][release-badge]
[![discord-badge-img]][discord-badge]

<!-- [![wiki-badge-img]][wiki] -->

  </div>
</div>

# Overview

This plugin allows you to import your RomM library into Playnite. It queries the RomM API to create Playnite library entries for each of your games. Installing a game in Playnite will download it from RomM and store it on your system, allowing you to launch it in your emulator of choice.

> [!WARNING]
> The plugin requires a RomM instance set up with IGDB API credentials, otherwise it won't work. You can find more information on how to generate and set credentials in the [docs](https://docs.romm.app/latest/Getting-Started/Generate-API-Keys/).

# Installation

To install and configure the RomM Playnite plugin, check out the [Installation Guide][docs-installation-guide]

# Code signing policy

> [!NOTE]
> Releases are not signed yet. This policy applies from the first signed release onwards.

Free code signing provided by [SignPath.io](https://signpath.io), certificate by [SignPath Foundation](https://signpath.org).

Only `RomM.dll` is signed. It is built from this repository by [GitHub Actions](./.github/workflows/build.yml), and every release needs manual approval before it is signed. Third-party libraries are included as published by their authors, and some of them are unsigned.

- Committers and reviewers: [Core developers](https://github.com/orgs/rommapp/teams/core-developers)
- Approvers: [Organization owners](https://github.com/orgs/rommapp/people?query=role%3Aowner)

**Privacy policy:** This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it. The plugin communicates with the RomM server that you configure, including to sync saves when you enable that feature.

# Contributing

To contribute to RomM Playnite plugin, please check [Contribution Guide](./CONTRIBUTING.md)

For setting up a local development environment (building, deploying, and debugging the plugin), see the [Development Guide](./DEVELOPMENT.md).

# Community

Join us on Discord, where you can ask questions, submit ideas, get help, showcase your collection, and discuss RomM with other users.

[![discord-invite]][discord-invite-url]

# Technical Support

If you have any issues with the plugin, please [open an issue](https://github.com/rommapp/playnite-plugin/issues/new) in this repository. If the issue is with RomM itself, open an issue in the [RomM repository](https://github.com/rommapp/romm/issues/new/choose).

# Project Support

Consider supporting the development of this project on Open Collective.

[![oc-donate-img]][oc-donate]

# Acknowledgement

This plugin is **very heavily** inspired by the excellent [Playnite EmuLibrary](https://github.com/psychonic/Playnite-EmuLibrary) by [@psychonic](https://github.com/psychonic).

<!-- Badges -->

[license-badge-img]: https://img.shields.io/github/license/rommapp/playnite-plugin?style=for-the-badge&color=a32d2a&kill_cache=2
[license-badge]: LICENSE
[release-badge-img]: https://img.shields.io/github/v/release/rommapp/playnite-plugin?style=for-the-badge&kill_cache=2
[release-badge]: https://github.com/rommapp/playnite-plugin/releases
[discord-badge-img]: https://img.shields.io/badge/discord-7289da?style=for-the-badge
[discord-badge]: https://discord.gg/P5HtHnhUDH

<!-- Links -->

[docs-installation-guide]: https://docs.romm.app/latest/Integrations/Playnite-plugin/
[discord-invite]: https://invidget.switchblade.xyz/P5HtHnhUDH
[discord-invite-url]: https://discord.gg/P5HtHnhUDH
[oc-donate-img]: https://opencollective.com/romm/donate/button.png?color=blue
[oc-donate]: https://opencollective.com/romm
