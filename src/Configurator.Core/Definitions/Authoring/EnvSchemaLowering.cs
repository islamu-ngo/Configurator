namespace Configurator.Core.Definitions.Authoring;

using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Configurator.Core.Composition;
using Configurator.Core.Dotenv;
using static EnvSchemaReader;

internal static class EnvSchemaLowering
{
    internal static EnvSchemaImportResult Lower(List<Directive> root, List<Item> items,
        EnvSchemaImportOptions options, Work work, bool project, CancellationToken cancellationToken)
    {
        string required = "true", sensitivity = "true";
        string? prefix = null, selector = null;
        var rootSeen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Directive d in root)
        {
            if (!rootSeen.Add(d.Name)) { Reject("env-schema-conflict", d.At); continue; }
            switch (d.Name)
            {
                case "defaultRequired" when d.Argument is { Form: '\0', Quoted: false, Text: "true" or "false" or "infer" } v:
                    required = v.Text; break;
                case "defaultSensitive" when Flag(d.Argument, out bool secret):
                    sensitivity = secret ? "true" : "false"; break;
                case "defaultSensitive" when d.Argument is { Text: "inferFromPrefix", Members: [{ Name: null, Value: { Form: '\0' } p }] }
                    && p.Text.Length != 0 && p.Text.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'):
                    sensitivity = "prefix"; prefix = p.Text; break;
                case "currentEnv" when d.Argument is { Form: '\0', Quoted: false } s
                    && s.Text.StartsWith('$') && DotenvCodec.IsEnvironmentKey(s.Text[1..]):
                    selector = s.Text[1..]; break;
                default: Reject("env-schema-root-option", d.At); continue;
            }
            work.Row(classification: "converted", code: "file-policy", d.At);
        }

        var classified = new List<(EnvSchemaField Field, JsonObject Schema, JsonObject Binding, HashSet<string> Reads)>();
        var inputs = items.GroupBy(item => item.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var floors = inputs.Keys.ToDictionary(key => key, key =>
        {
            Item item = inputs[key];
            bool? explicitFloor = item.Directives.Any(d => d.Name == "sensitive") ? true :
                item.Directives.Any(d => d.Name == "public") ? false : null;
            return item.Directives.Any(d => d.Name == "internal") ||
                item.Formula?.Text is "op" or "awsSecret" or "varlock" or "keychain" or "randomHex" or "randomString" ||
                (explicitFloor ?? (prefix is null ? sensitivity == "true" : !key.StartsWith(prefix, StringComparison.Ordinal)));
        }, StringComparer.Ordinal);
        var dependents = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (Item i in inputs.Values)
        {
            foreach (string read in Reads(i))
                if (inputs.ContainsKey(read))
                {
                    if (!dependents.TryGetValue(read, out var targets)) dependents[read] = targets = [];
                    targets.Add(i.Key);
                }
        }
        var protectedQueue = new Queue<string>(floors.Where(p => p.Value).Select(p => p.Key));
        while (protectedQueue.TryDequeue(out var controller))
            if (dependents.TryGetValue(controller, out var targets))
                foreach (string target in targets)
                    if (!floors[target]) { floors[target] = true; protectedQueue.Enqueue(target); }

        foreach (Item item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            bool? presence = null, protection = null;
            bool internalField = false, manual = false;
            Directive? type = null;
            Directive? guard = null;
            foreach (Directive d in item.Directives)
            {
                if (d.Name is "docs" or "tag" or "deprecated" or "example" or "placeholder" or "icon")
                {
                    if (HasExecutableShape(d.Argument, outermost: true))
                    {
                        Reject("env-schema-expression", d.At);
                        continue;
                    }
                }
                string group = d.Name switch
                {
                    "required" or "optional" => "presence",
                    "public" or "sensitive" => "protection",
                    _ => d.Name
                };
                if (d.Name is not ("docs" or "tag" or "example") && !seen.Add(group))
                { Reject("env-schema-conflict", d.At); continue; }
                switch (d.Name)
                {
                    case "required" when d.Argument is null: presence = true; break;
                    case "optional" when d.Argument is null: presence = false; break;
                    case "public" when d.Argument is null: protection = false; break;
                    case "sensitive" when d.Argument is null: protection = true; break;
                    case "internal" when d.Argument is null: internalField = true; break;
                    case "type" when d.Argument is not null: type = d; break;
                    case "when" when d.Argument is not null: guard = d; break;
                    case "docs" or "tag" or "deprecated" or "example" or "placeholder": break;
                    case "icon": work.Row(classification: "discarded", code: "asset-not-acquired", d.At); break;
                    case "proxy" or "cache" or "redact" or "encrypt" or "codegen"
                        when d.Argument is null:
                        work.Row(classification: "advisory", code: "runtime-hint", d.At); break;
                    case "import": Reject("env-schema-import", d.At); break;
                    case "plugin" or "shell" or "exec": Reject("env-schema-execution", d.At); break;
                    case "regex": Reject("env-schema-constraint", d.At); break;
                    case "disable" or "inject" or "cascade": Reject("env-schema-runtime-effect", d.At); break;
                    case "defaultRequired" or "defaultSensitive" or "currentEnv": Reject("env-schema-attachment", d.At); break;
                    case "required" or "optional" or "public" or "sensitive" or "internal" or "type":
                        Reject("env-schema-option", d.At); break;
                    default: Reject("env-schema-directive", d.At); break;
                }
            }
            JsonObject? generation = null;
            JsonObject? derived = null;
            if (item.Expression && item.Literal is { } expression)
            {
                if (Calls(expression, out string function, out string args))
                {
                    if (function is "op" or "awsSecret" or "varlock" or "keychain" && SingleArgument(args))
                    {
                        if (options.Unsupported == EnvSchemaUnsupportedPolicy.ManualSecret)
                        {
                            manual = true;
                            work.Row(classification: "converted", code: "manual-application-value", item.At);
                        }
                        else Reject("env-schema-resolver", item.At);
                    }
                    else if (function is "randomHex" or "randomString" or "uuidv4" or "md5")
                    {
                        generation = Generator(function: function, args: args);
                        if (generation is null) Reject("env-schema-generator", item.At);
                        else work.Row(classification: "converted", code: "local-generation", item.At);
                    }
                    else if (item.Formula is { } formula)
                        derived = StaticExpression(formula);
                    if (!manual && generation is null && derived is null &&
                        function is not ("op" or "awsSecret" or "varlock" or "keychain" or "randomHex" or "randomString" or "uuidv4" or "md5"))
                        Reject("env-schema-expression", item.At);
                    else if (function is "op" or "awsSecret" or "varlock" or "keychain" && !SingleArgument(args))
                        Reject("env-schema-expression", item.At);
                }
                else if (item.Formula is { Form: '\0' } reference) derived = StaticExpression(reference);
                else Reject("env-schema-expression", item.At);
                if (derived is null && item.Formula is { Form: '\0' } && item.Literal!.StartsWith('$'))
                    Reject("env-schema-expression", item.At);
                if (required == "infer" && presence is null && !manual && generation is null && derived is null)
                    Reject("env-schema-inference", item.At);
            }
            var literal = item.Expression ? EnvSchemaLiteralState.Absent : item.Literal switch
            {
                null => EnvSchemaLiteralState.Absent,
                "" => EnvSchemaLiteralState.Empty,
                _ => EnvSchemaLiteralState.Present
            };
            bool isRequired = presence ?? (required == "true" || required == "infer" &&
                (literal == EnvSchemaLiteralState.Present || manual || generation is not null));
            bool isSensitive = floors[item.Key] || protection == true;
            var node = new JsonObject { ["type"] = "string" };
            var ext = new JsonObject { ["sensitivity"] = isSensitive ? "secret" : "public" };
            node["x-configurator"] = ext;
            JsonObject binding = new() { ["from"] = "/" + item.Key };
            JsonObject? when = null;
            if (guard is not null)
            {
                Value? predicate = Unwrap(guard.Argument);
                when = predicate is null ? null : StaticPredicate(predicate, selector);
                if (when is null || isSensitive && ContainsTextLiteral(when))
                    Reject("env-schema-condition", guard.At);
                else work.Row(classification: "converted", code: "condition", guard.At);
            }
            if (derived is not null)
            {
                if (type is not null || presence is not null || internalField ||
                    isSensitive && ContainsTextLiteral(derived))
                    Reject("env-schema-expression", item.At);
                binding = new() { ["derive"] = derived };
                isRequired = false;
                work.Row(classification: "converted", code: "derived-binding", item.At);
            }
            if (when is not null)
            {
                binding["when"] = when.DeepClone();
                if (derived is null) ext["applicableWhen"] = when;
            }
            if (type is not null)
            {
                bool valid = ApplyProjectedType(type.Argument!, schema: node, @extension: ext, binding: binding, out bool narrow);
                if (!valid || isSensitive && (node.ContainsKey("enum") || ext.ContainsKey("startsWith")
                    || ext.ContainsKey("endsWith") || ext.ContainsKey("urlOptions")))
                    Reject("env-schema-constraint", type.At);
                else
                {
                    work.Row(classification: "converted", code: "type-constraint", type.At);
                    if (narrow) work.Row(classification: "advisory", code: "narrow-format", type.At);
                }
            }
            string valueType = node["type"]!.GetValue<string>();
            if (isRequired && valueType == "string") ext["notBlank"] = true;
            if (generation is not null)
            {
                if (valueType != "string") Reject("env-schema-constraint", item.At);
                else ext["secret"] = generation;
            }
            bool isReviewedPublic = !isSensitive && options.Metadata == EnvSchemaMetadata.Reviewed;
            string? publicDefault = null;
            if (!item.Expression && item.Literal is { } sourceDefault)
            {
                if (isReviewedPublic && SafeText(sourceDefault, 1024, empty: true))
                {
                    publicDefault = sourceDefault;
                    if (sourceDefault.Length != 0) ext["defaultText"] = sourceDefault;
                    work.Row(classification: "retained", code: "descriptive-default", item.At);
                }
                else work.Row(classification: "discarded", code: "default-not-public", item.At);
            }
            if (item.Description is { Length: > 0 } description)
            {
                if (isReviewedPublic && SafeText(description, 1024))
                {
                    node["description"] = description;
                    work.Row(classification: "retained", code: "description", item.At);
                }
                else work.Row(classification: "discarded", code: "description-not-public", item.At);
            }
            JsonArray links = new(), tags = new(), examples = new();
            foreach (Directive d in item.Directives)
            {
                if (HasExecutableShape(d.Argument, outermost: true)) continue;
                switch (d.Name)
                {
                    case "deprecated":
                        node["deprecated"] = true;
                        if (isReviewedPublic && OneText(d.Argument, out string message) && SafeText(message, 2048))
                            ext["deprecationMessage"] = message;
                        else if (d.Argument is not null) work.Row(classification: "discarded", code: "deprecation-text", d.At);
                        work.Row(classification: "retained", code: "deprecation", d.At);
                        break;
                    case "docs":
                        if (isReviewedPublic && links.Count < 4 &&
                            d.Argument?.Members is [{ Name: null, Value: { Form: '\0' } title },
                            { Name: null, Value: { Form: '\0' } url }] &&
                            SafeText(title.Text, 128) && SafeLink(url.Text))
                        {
                            links.Add(new JsonObject { ["title"] = title.Text, ["url"] = url.Text });
                            work.Row(classification: "retained", code: "docs-link", d.At);
                        }
                        else work.Row(classification: "discarded", code: "docs-link", d.At);
                        break;
                    case "tag":
                        if (d.Argument?.Members is { Count: > 0 } members)
                            foreach (Argument tag in members)
                                if (tags.Count < DefinitionTags.MaximumCount && tag is { Name: null, Value: { Form: '\0' } atom }
                                    && DefinitionTags.IsSlug(atom.Text) &&
                                    !tags.Any(t => t!.GetValue<string>() == atom.Text))
                                    tags.Add(atom.Text);
                                else Reject("env-schema-tag", d.At);
                        else Reject("env-schema-tag", d.At);
                        work.Row(classification: isReviewedPublic ? "retained" : "discarded", code: "tag", d.At);
                        break;
                    case "placeholder":
                        if (isReviewedPublic && valueType != "boolean" && OneText(d.Argument, out string hint) && SafeText(hint, 256))
                        { ext["placeholder"] = hint; work.Row(classification: "retained", code: "placeholder", d.At); }
                        else work.Row(classification: "discarded", code: "placeholder", d.At);
                        break;
                    case "example":
                        if (isReviewedPublic && examples.Count < 16 && OneText(d.Argument, out string example)
                            && SafeText(example, 1024) && Example(@type: valueType, text: example) is { } typed)
                        { examples.Add(typed); work.Row(classification: "retained", code: "example", d.At); }
                        else work.Row(classification: "discarded", code: "example", d.At);
                        break;
                }
            }
            if (links.Count != 0)
            {
                var guidance = new JsonObject();
                if (links.Count != 0) guidance["links"] = links;
                ext["guidance"] = guidance;
            }
            if (isReviewedPublic && tags.Count != 0) ext["tags"] = tags;
            if (examples.Count != 0) node["examples"] = examples;
            if (type is not null || generation is not null)
            {
                try
                {
                    using var proof = JsonDocument.Parse(node.ToJsonString());
                    _ = DefinitionNodeReader.Read(proof.RootElement, new SortedSet<string>(StringComparer.Ordinal),
                        publicAncestors: true, secretAncestors: false, proof.RootElement, [], work.Budget, 2);
                }
                catch (DefinitionException) { Reject("env-schema-admission", type?.At ?? item.At); }
            }
            work.Row(classification: "retained", code: "field", item.At);
            classified.Add((new(item.Key, item.At, valueType, @required: isRequired, sensitive: isSensitive, internalField: internalField, requiresManualInput: manual,
                literal, publicDefault, project || isReviewedPublic ? [.. tags.Select(t => t!.GetValue<string>())] : [],
                derived is not null), node, binding, Reads(item)));
        }
        var all = classified.GroupBy(x => x.Field.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        if (selector is not null && !all.TryGetValue(selector, out _))
            Reject("env-schema-selector", root.First(d => d.Name == "currentEnv").At);
        else if (selector is not null && (all[selector].Field.Type != "string" || all[selector].Field.Internal || all[selector].Field.Derived))
            Reject("env-schema-selector", root.First(d => d.Name == "currentEnv").At);
        foreach (var item in classified)
            foreach (string read in item.Reads)
                if (!all.TryGetValue(read, out var source) || source.Field.Internal || source.Field.Derived)
                    Reject("env-schema-reference", item.Field.Position);

        if (work.Errors.Count == 0 && classified.Any(x => x.Reads.Count != 0 || x.Binding.ContainsKey("when") || x.Field.Derived))
        {
            var proofProperties = new JsonObject();
            foreach (var (field, schema, _, _) in classified)
                if (!field.Derived && !field.Internal) proofProperties.Add(field.Key, schema.DeepClone());
            try
            {
                using var proof = JsonDocument.Parse(new JsonObject
                {
                    ["type"] = "object",
                    ["additionalProperties"] = false,
                    ["properties"] = proofProperties
                }.ToJsonString());
                var capabilities = new SortedSet<string>(StringComparer.Ordinal);
                var compiled = DefinitionNodeReader.Read(proof.RootElement, capabilities, publicAncestors: true, secretAncestors: false,
                    proof.RootElement, [], work.Budget, 1);
                DefinitionAdmission.ValidateApplicability(compiled, capabilities);
                foreach (var (field, _, intent, _) in classified)
                {
                    try
                    {
                        using var descriptor = JsonDocument.Parse(intent.ToJsonString());
                        if (descriptor.RootElement.TryGetProperty("derive", out var expression))
                            DefinitionStringExpression.Read(expression).Bind(compiled);
                        if (descriptor.RootElement.TryGetProperty("when", out var predicate))
                            DefinitionAdmission.ValidateCondition(predicate, compiled, capabilities);
                    }
                    catch (DefinitionException) { Reject("env-schema-expression", field.Position); }
                }
            }
            catch (DefinitionException) { Reject("env-schema-condition", new(Line: 1, Column: 1)); }
        }

        if (work.Errors.Count != 0) return work.Finish(null);
        var keys = classified.Select(pair => pair.Field.Key).ToHashSet(StringComparer.Ordinal);
        var tagIndex = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (field, _, _, _) in classified)
            foreach (string tag in field.Tags)
            {
                if (!tagIndex.TryGetValue(tag, out var matches)) tagIndex.Add(tag, matches = []);
                matches.Add(field.Key);
            }
        var pick = Selection(options.Pick, keys, project);
        var omit = Selection(options.Omit, keys, project);
        var bind = Selection(options.Bind, keys, allowTags: false);
        if (work.Errors.Count != 0) return work.Finish(null);
        var properties = new JsonObject();
        var must = new JsonArray();
        var fields = ImmutableArray.CreateBuilder<EnvSchemaField>();
        var bindings = new JsonObject();
        bool Selected(EnvSchemaField f) => !f.Internal &&
            (pick is null || pick.Contains(f.Key)) && omit?.Contains(f.Key) != true;
        foreach ((EnvSchemaField field, JsonObject node, JsonObject intent, HashSet<string> reads) in classified)
        {
            if (!Selected(field))
            {
                work.Row(classification: "discarded", code: field.Internal ? "internal" : "selection", field.Position);
                continue;
            }
            if (reads.Any(read => !Selected(all[read].Field)))
                Reject("env-schema-reference", field.Position);
            if (bind is null || bind.Contains(field.Key))
            {
                if (bindings.Count == 1024) throw new CompositionException(CompositionFailureCode.LimitExceeded);
                bindings.Add(field.Key, intent);
            }
            if (!field.Derived) properties.Add(field.Key, node);
            fields.Add(field);
            if (field.Required) must.Add(field.Key);
        }
        var configuration = new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["properties"] = properties,
            ["required"] = must,
            ["x-configurator"] = new JsonObject { ["sensitivity"] = "public" }
        };
        if (!project) try
            {
                using var proof = JsonDocument.Parse(configuration.ToJsonString());
                _ = DefinitionNodeReader.Read(proof.RootElement, new SortedSet<string>(StringComparer.Ordinal),
                    publicAncestors: true, secretAncestors: false, proof.RootElement, new HashSet<string>(StringComparer.Ordinal),
                    work.Budget, 1);
            }
            catch (DefinitionException) { Reject("env-schema-admission", new(Line: 1, Column: 1)); }
        return work.Finish(new(configuration, fields.ToImmutable(), bindings, options));

        void Reject(string code, EnvSchemaPosition at)
        {
            work.Error(code, at);
            work.Row(classification: "unsupported", code: code, at);
        }
        HashSet<string>? Selection(IReadOnlyList<string>? selection, HashSet<string> declared, bool allowTags)
        {
            if (selection is null) return null;
            if (selection.Count > CompositionLimits.DefaultMappingEntries)
                throw new CompositionException(CompositionFailureCode.LimitExceeded);
            var result = new HashSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string key in selection)
            {
                if (!seen.Add(key)) Reject("env-schema-selection", new(Line: 1, Column: 1));
                else if (allowTags && key == "*" && selection.Count == 1) result.UnionWith(declared);
                else if (allowTags && key.StartsWith('#') && tagIndex.TryGetValue(key[1..], out var matches))
                    result.UnionWith(matches);
                else if (declared.Contains(key)) result.Add(key);
                else Reject("env-schema-selection", new(Line: 1, Column: 1));
            }
            return result;
        }
        HashSet<string> Reads(Item item)
        {
            var reads = new HashSet<string>(StringComparer.Ordinal);
            if (item.Formula?.Text is not ("op" or "awsSecret" or "varlock" or "keychain" or "randomHex" or "randomString"))
                Add(item.Formula);
            foreach (Directive directive in item.Directives)
                if (directive.Name == "when") Add(directive.Argument);
            return reads;

            void Add(Value? value)
            {
                if (value is null) return;
                work.Budget.ParserEvent();
                if (RefKey(value) is { } key) reads.Add(key);
                if (value.Text == "forEnv" && selector is not null) reads.Add(selector);
                foreach (var argument in value.Members ?? []) Add(argument.Value);
            }
        }
    }

    private static Value? Unwrap(Value? v) => v?.Members is [{ Name: null } a] ? a.Value : v;
    private static string? RefKey(Value v) => v is { Form: '\0', Quoted: false } &&
        v.Text.StartsWith('$') && DotenvCodec.IsEnvironmentKey(v.Text[1..]) ? v.Text[1..] : null;
    private static JsonObject Reference(string key) => new() { ["scope"] = "root", ["path"] = "/" + key };
    private static JsonObject? StaticExpression(Value v, int depth = 1)
    {
        if (depth > 8) return null;
        if (RefKey(v) is { } key) return new() { ["op"] = "ref", ["reference"] = Reference(key) };
        if (Scalar(v) is { } scalar) return new() { ["op"] = "literal", ["value"] = scalar };
        string? operation = v.Text switch
        {
            "concat" or "lower" or "upper" or "slug" => v.Text,
            "urlHost" => "url-host",
            "urlOrigin" => "url-origin",
            _ => null
        };
        if (operation is null || v.Form != '(' || v.Members is not { Count: >= 1 and <= 16 } args ||
            operation != "concat" && args.Count != 1) return null;
        JsonArray operands = [];
        foreach (Argument arg in args)
        {
            if (arg.Name is not null || StaticExpression(arg.Value, depth + 1) is not { } operand) return null;
            operands.Add(operand);
        }
        return new() { ["op"] = operation, ["operands"] = operands };
    }

    private static JsonObject? StaticPredicate(Value v, string? selector, int depth = 1)
    {
        if (depth > 8 || v.Form != '(' || v.Members is not { Count: >= 1 and <= 16 } args ||
            args.Any(a => a.Name is not null)) return null;
        if (v.Text is "and" or "or" or "not")
        {
            if (v.Text == "not" && args.Count != 1) return null;
            JsonArray operands = [];
            foreach (Argument a in args)
            {
                if (StaticPredicate(a.Value, selector, depth + 1) is not { } operand) return null;
                operands.Add(operand);
            }
            return new() { ["op"] = v.Text switch { "and" => "all", "or" => "any", _ => "not" }, ["operands"] = operands };
        }
        string? target = RefKey(args[0].Value);
        if (v.Text == "forEnv" && selector is not null && args.Count == 1 && Scalar(args[0].Value) is { } env &&
            env.TryGetValue<string>(out _))
            return Equal(selector, env);
        if (v.Text == "eq" && target is not null && args.Count == 2)
        {
            if (RefKey(args[1].Value) is { } other)
                return new() { ["op"] = "equalsRef", ["reference"] = Reference(target), ["otherReference"] = Reference(other) };
            if (Scalar(args[1].Value) is { } value) return Equal(target, value);
        }
        if (target is not null && args.Count == 1 && v.Text == "isEmpty")
            return new()
            {
                ["op"] = "any",
                ["operands"] = new JsonArray(
                new JsonObject
                {
                    ["op"] = "not",
                    ["operands"] = new JsonArray(
                    new JsonObject { ["op"] = "exists", ["reference"] = Reference(target) })
                },
                Equal(target, JsonValue.Create("")!))
            };
        return null;

        static JsonObject Equal(string name, JsonValue value)
            => new() { ["op"] = "equals", ["reference"] = Reference(name), ["value"] = value };
    }

    private static JsonValue? Scalar(Value v) => v.Form != '\0' ? null :
        v.Quoted && SafeText(v.Text, 1024, empty: true) ? JsonValue.Create(v.Text) :
        Flag(v, out bool b) ? JsonValue.Create(b) :
        Number(v, out decimal amount) ? JsonValue.Create(amount) : null;

    private static bool ContainsTextLiteral(JsonNode node) => node switch
    {
        JsonObject obj => obj.Any(p => p.Key == "value" && p.Value is JsonValue value &&
            value.TryGetValue<string>(out string? text) && text.Length != 0 ||
            p.Value is JsonArray or JsonObject && ContainsTextLiteral(p.Value)),
        JsonArray list => list.Any(child => child is not null && ContainsTextLiteral(child)),
        _ => false
    };

    private static bool ApplyProjectedType(Value type, JsonObject schema, JsonObject extension, JsonObject binding,
        out bool narrow)
    {
        if (type.Text is not ("array" or "record")) return ApplyType(type, node: schema, ext: extension, out narrow);
        narrow = false;
        bool array = type.Text == "array";
        if (type.Quoted || type.Form != '(' || type.Members is not { Count: > 0 } args) return false;
        var names = new HashSet<string>(StringComparer.Ordinal);
        Value? child = null;
        string? encoding = null, separator = null;
        schema["type"] = array ? "array" : "object";
        foreach (Argument a in args)
        {
            if (a.Name is not { } name || !names.Add(name)) return false;
            if (name == (array ? "items" : "values")) child = a.Value;
            else if (name == "encoding" && a.Value is { Form: '\0', Quoted: false, Text: "json" or "delimiter" })
                encoding = a.Value.Text;
            else if (name == "separator" && a.Value is { Form: '\0', Quoted: true })
                separator = a.Value.Text;
            else if (Natural(a.Value, out int limit) && limit <= 4096 &&
                (array ? name is "minItems" or "maxItems" : name is "minProperties" or "maxProperties"))
                schema[name] = limit;
            else return false;
        }
        if (child is null || encoding is null || encoding == "json" && separator is not null ||
            encoding == "delimiter" && (!array || !DotenvCompoundValue.IsSeparator(separator))) return false;
        var nested = new JsonObject { ["type"] = "string" };
        var metadata = new JsonObject { ["sensitivity"] = extension["sensitivity"]!.DeepClone() };
        if (!ApplyType(child, node: nested, ext: metadata, out narrow)) return false;
        if (metadata["sensitivity"]!.GetValue<string>() == "secret" &&
            (nested.ContainsKey("enum") || metadata.ContainsKey("startsWith") ||
                metadata.ContainsKey("endsWith") || metadata.ContainsKey("urlOptions"))) return false;
        nested["x-configurator"] = metadata;
        schema[array ? "items" : "additionalProperties"] = nested;
        binding["encoding"] = encoding;
        if (separator is not null) binding["separator"] = separator;
        return true;
    }

    private static bool ApplyType(Value type, JsonObject node, JsonObject ext, out bool narrow)
    {
        narrow = false;
        if (type.Quoted || type.Form is not ('\0' or '(')) return false;
        List<Argument> args = type.Members ?? [];
        var labels = new HashSet<string>(StringComparer.Ordinal);
        foreach (var a in args)
            if (a.Name is not null && !labels.Add(a.Name)) return false;
        switch (type.Text)
        {
            case "string":
                foreach (Argument a in args)
                {
                    if (a.Name is "startsWith" or "endsWith" && a.Value.Form == '\0' && SafeText(a.Value.Text, 1024))
                        ext[a.Name] = a.Value.Text;
                    else if (a.Name is "minLength" or "maxLength" or "isLength" && Natural(a.Value, out int length))
                    {
                        if (a.Name != "maxLength") node["minLength"] = length;
                        if (a.Name != "minLength") node["maxLength"] = length;
                    }
                    else return false;
                }
                return !(labels.Contains("isLength") && (labels.Contains("minLength") || labels.Contains("maxLength")));
            case "number":
                node["type"] = "number";
                foreach (Argument a in args)
                {
                    if (a.Name == "isInt" && Flag(a.Value, out bool integer)) node["type"] = integer ? "integer" : "number";
                    else if (a.Name is "min" or "max" or "isDivisibleBy" && Number(a.Value, out decimal amount)
                        && (a.Name != "isDivisibleBy" || amount > 0))
                        node[a.Name switch { "min" => "minimum", "max" => "maximum", _ => "multipleOf" }] = amount;
                    else return false;
                }
                return true;
            case "boolean": node["type"] = "boolean"; return args.Count == 0;
            case "port":
                node["type"] = "integer";
                node["minimum"] = 1;
                node["maximum"] = 65535;
                return args.Count == 0;
            case "enum":
                if (args.Count == 0 || args.Any(a => a.Name is not null || a.Value.Form != '\0'
                    || !SafeText(a.Value.Text, 1024, empty: true) || a.Value.Text.Contains('$', StringComparison.Ordinal))) return false;
                if (args.Select(a => a.Value.Text).Distinct(StringComparer.Ordinal).Count() != args.Count) return false;
                node["enum"] = new JsonArray(args.Select(a => (JsonNode?)JsonValue.Create(a.Value.Text)).ToArray());
                return true;
            case "url":
                node["format"] = "uri";
                var settings = new JsonObject();
                foreach (Argument a in args)
                {
                    if (a.Name == "allowedProtocols" && a.Value is { Form: '[', Members: { Count: > 0 } schemes }
                        && schemes.All(s => s.Name is null && s.Value.Form == '\0'))
                        settings["allowedSchemes"] = new JsonArray(schemes.Select(s => (JsonNode?)JsonValue.Create(s.Value.Text)).ToArray());
                    else if (a.Name is "allowNoHost" or "noTrailingSlash" && Flag(a.Value, out bool flag))
                        settings[a.Name] = flag;
                    else return false;
                }
                if (settings.Count != 0) ext["urlOptions"] = settings;
                return true;
            default:
                string? format = type.Text switch
                {
                    "domain" => "hostname",
                    "email" => "email-address",
                    "ipv4" => "ipv4",
                    "ipv6" => "ipv6",
                    "ip" => "ip-address",
                    "semver" => "semver",
                    "uuid" => "uuid",
                    "duration" => "duration",
                    "isoDate" => "iso-date",
                    "isoDateTime" => "iso-datetime",
                    "timeZone" => "iana-timezone",
                    _ => null
                };
                if (format is null || args.Count != 0) return false;
                narrow = type.Text is "domain" or "isoDate" or "isoDateTime";
                node["format"] = format;
                return true;
        }
    }

    private static bool OneText(Value? value, out string text)
    {
        value = value?.Members is [{ Name: null } item] ? item.Value : value;
        text = value?.Text ?? "";
        return value is { Form: '\0' };
    }
    private static bool HasExecutableShape(Value? value, bool outermost = false) => value is not null &&
        ((!outermost && value.Form == '(' && value.Text.Length != 0) ||
            (!value.Quoted && (value.Text.Contains('`', StringComparison.Ordinal) || value.Text.Contains('$', StringComparison.Ordinal))) ||
            value.Members?.Any(member => HasExecutableShape(member.Value)) == true);
    private static bool SafeText(string text, int limit, bool empty = false) => text.Length <= limit
        && (empty || !string.IsNullOrWhiteSpace(text)) && !text.Any(char.IsControl)
        && !text.Contains("${", StringComparison.Ordinal) && !text.Contains("{{", StringComparison.Ordinal)
        && !text.Contains("}}", StringComparison.Ordinal) && !text.Contains('<', StringComparison.Ordinal)
        && !text.Contains('>', StringComparison.Ordinal);
    private static bool SafeLink(string text) => SafeText(text, 2048) && !text.Any(char.IsWhiteSpace)
        && Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) && uri.Scheme == "https"
        && uri.Host.Length > 0 && uri.UserInfo.Length == 0 && uri.Query.Length == 0;
    private static bool Flag(Value? value, out bool result)
    {
        result = value?.Text == "true";
        return value is { Form: '\0', Quoted: false, Text: "true" or "false" };
    }
    private static bool Natural(Value value, out int result)
    {
        result = 0;
        return value is { Form: '\0', Quoted: false } &&
            int.TryParse(value.Text, NumberStyles.None, CultureInfo.InvariantCulture, out result);
    }
    private static bool Number(Value value, out decimal result)
    {
        result = 0;
        return value is { Form: '\0', Quoted: false } && decimal.TryParse(value.Text,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out result);
    }
    private static JsonValue? Example(string type, string text) => type switch
    {
        "string" => JsonValue.Create(text),
        "boolean" when text is "true" or "false" => JsonValue.Create(text == "true"),
        "integer" when long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long i) => JsonValue.Create(i),
        "number" when Number(new(text), out decimal d) => JsonValue.Create(d),
        _ => null
    };
    private static bool Calls(string expression, out string function, out string args)
    {
        int paren = expression.IndexOf('(', StringComparison.Ordinal);
        function = paren > 0 ? expression[..paren] : "";
        args = paren > 0 && expression.EndsWith(')') ? expression[(paren + 1)..^1].Trim() : "";
        return paren > 0 && expression.EndsWith(')') && function.All(char.IsAsciiLetterOrDigit);
    }
    private static bool SingleArgument(string args)
    {
        if (args.Length < 3 || args[0] is not ('\'' or '"') || args[^1] != args[0]) return false;
        return args.AsSpan(start: 1, length: args.Length - 2).IndexOfAny(value0: args[0], value1: '\\', value2: '`') < 0
            && !args.Contains("${", StringComparison.Ordinal) && !args.Contains("$(", StringComparison.Ordinal);
    }
    private static JsonObject? Generator(string function, string args)
    {
        if (!int.TryParse(args, NumberStyles.None, CultureInfo.InvariantCulture, out int length)) return null;
        if (function == "randomHex" && length is >= 32 and <= 8192 && length % 2 == 0)
            return new()
            {
                ["kind"] = "opaque-token",
                ["acquisition"] = "local",
                ["encoding"] = "hex",
                ["generation"] = new JsonObject { ["bytes"] = length / 2 }
            };
        if (function == "randomString" && length is >= 22 and <= 1024)
            return new()
            {
                ["kind"] = "password",
                ["acquisition"] = "local",
                ["constraints"] = new JsonObject { ["allowedSymbols"] = "" },
                ["generation"] = new JsonObject { ["length"] = length }
            };
        return null;
    }
}
