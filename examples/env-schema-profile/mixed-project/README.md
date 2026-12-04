# Prepare a bilingual bulletin

The [root project](configurator.yaml) reuses the declarations in
[app.env.schema](app.env.schema). That file defines two application inputs:
a required title and an optional footer. It contains no answers or application
identity. The root chooses the Compose dialect and supplies the English labels;
the JSON fragments supply a [section](fragments/presentation.json) and
[Arabic labels](fragments/locale-ar.json). The wire keys stay the same in
both languages.

On a supported native host, run the following from the repository root.
Use a new output path: building does not replace an existing file.

```bash
islamu-configurator definition build \
  --source examples/env-schema-profile/mixed-project/configurator.yaml \
  --output bulletin-definition.json
```

Give `bulletin-definition.json`, not the fragments, to a Browser client.
Compiling does not read answers, contact a target, or install anything.
At preparation time a missing title blocks completion; an unsupplied footer
does not produce a bare `BULLETIN_FOOTER` line. The Arabic locale changes
the editor labels, not the contents of `bulletin.env`.
