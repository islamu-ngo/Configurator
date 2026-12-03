# Read Configurator's agent guides offline

In the Browser package, open `wwwroot/llms.txt` as text. It links to the
public skill text and the discovery index. No Browser app startup, skill
installer, network resolver, account, or credentials are needed.

- [CLI skill](../../skills/configurator-cli/SKILL.md) explains how to inspect a
  local definition and the standalone 0.0.1 command contracts.
- [Integration skill](../../skills/configurator-integrate/SKILL.md) explains how
  to write and test a public definition. Follow its resource links in place.

Agent readers can instead open `.well-known/agent-skills/index.json` from the
package's `wwwroot/`. Resolve
each skill URL relative to that index and compare SHA-256 against the listed
`sha256:` digest before reading it. The CLI entry is a single Markdown file.
Open or extract the integration ZIP into a separate directory and start at its
root `SKILL.md`; the resource links also work inside the extracted tree.

The digest checks agreement with this index, not publisher identity or operator
authorization. Discovery describes public inputs and synthetic workflows.
Keep real answers, credentials, and prepared files private. The target still
owns validation, authorization, and apply.
