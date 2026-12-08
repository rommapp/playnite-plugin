# Contributing to RomM Playnite plugin

Thank you for considering contributing to RomM Playnite plugin! This document outlines some guidelines to help you get started with your contributions.

**If you're looking to implement a large feature or make significant changes to the project, it's best to open an issue first AND join the Discord to discuss your ideas with the maintainers.**

## Code of Conduct

Please note that this project adheres to the Contributor Covenant [code of conduct](https://github.com/rommapp/.github/blob/main/CODE_OF_CONDUCT.md). By participating in this project, you are expected to uphold this code.

## Contributing to the Docs

If you would like to contribute to the project's [documentation](https://docs.romm.app/latest/Integrations/Playnite-plugin/), open a pull request against [the docs repo](https://github.com/rommapp/docs). We welcome any contributions that help improve the documentation (new pages, updates, or corrections).

## How to Contribute Code

**WIP**

## Claude Code skills

Shared skills for code review and writing come from the `rommapp-skills` marketplace ([rommapp/agent-skills](https://github.com/rommapp/agent-skills)). `.claude/settings.json` registers it once you trust the folder, but trusting it installs nothing, so install the plugins once per checkout:

```sh
claude plugin install "review@rommapp-skills" --scope project
claude plugin install "writing@rommapp-skills" --scope project
```

They're namespaced, such as `/review:security-audit` and `/writing:plain-prose`.

## Pull Request Guidelines

- Make sure your code follows the project's coding standards.
- Test your changes locally before opening a pull request.
- Update the documentation if necessary.
- Ensure all existing tests pass, and add new tests for new functionality.
- Use clear and descriptive titles and descriptions for your pull requests.

## Code Style

**WIP**

## Issue Reporting

If you encounter any bugs or have suggestions for improvements, please [create an issue](https://github.com/rommapp/playnite-plugin/issues) on GitHub. Provide as much detail as possible, including steps to reproduce the issue if applicable.

## Licensing

By contributing to RomM Playnite plugin, you agree that your contributions will be licensed under the project's [LICENSE](LICENSE).

---

Thank you for contributing to RomM Playnite plugin! Your help is greatly appreciated.
