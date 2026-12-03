---
name: configurator-cli
description: Inspect a local Configurator definition and its machine contracts with the standalone CLI before preparing configuration. Use the integration skill to author definitions.
license: MIT
compatibility: Requires the standalone islamu-configurator 0.0.1 CLI. No SDK, account, network access, or target startup is required.
---

# Inspect Configurator from the standalone CLI

1. Use the installed `islamu-configurator --version`, `info --machine`, and
   `--help` to confirm the executable and its supported operations. Expect
   `islamu-configurator-command/v0.0.1` for the machine result schema.
2. Discover the bundled contracts with `islamu-configurator schema list --machine`.
   To read a contract offline, use `schema export --kind command --text` or
   select another kind from the list. Use each command's help for current arguments.
3. Use `islamu-configurator definition check --source <public-source> --machine`
   for admission and `definition describe --source <public-source> --machine`
   for public field and output metadata. Check the exit status and structured
   result; do not treat successful inspection as target validation.
4. Before promising a restricted save, check `islamu-configurator doctor --require
   protected-write --machine` on the actual native host. Do not substitute an
   ordinary write when protection is unavailable.

Work from declared public inputs and synthetic cases. Never collect credentials
or paste private answers or prepared artifacts into prompts, arguments, or
reports. Preparation does not authorize applying files or restarting the target.
