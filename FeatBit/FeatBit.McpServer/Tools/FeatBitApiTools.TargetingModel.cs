using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FeatBit.McpServer.Tools;

public partial class FeatBitApiTools
{
    private const string InSegment = "User is in segment";
    private const string NotInSegment = "User is not in segment";

    private static readonly string[] ConditionOperators =
    [
        "LessThan", "BiggerThan", "LessEqualThan", "BiggerEqualThan", "Equal", "NotEqual",
        "Contains", "NotContain", "StartsWith", "EndsWith", "MatchRegex", "NotMatchRegex",
        "IsOneOf", "NotOneOf", "IsTrue", "IsFalse",
        "SemVerIsOneOf", "SemVerNotOneOf", "SemVerLessThan", "SemVerLessEqualThan",
        "SemVerBiggerThan", "SemVerBiggerEqualThan"
    ];

    private static async Task<string> GuardAsync(Func<Task<string>> action)
    {
        try
        {
            return await action();
        }
        catch (ToolInputException ex)
        {
            return ex.RawResponse ?? JsonSerializer.Serialize(new { error = ex.Message });
        }
        catch (JsonException ex)
        {
            return JsonSerializer.Serialize(new { error = $"Invalid JSON: {ex.Message}" });
        }
    }

    // === Reading API responses ===

    private async Task<JsonObject> GetDataAsync(string path)
    {
        var raw = await _apiClient.GetAsync(path);
        return ReadData(raw) as JsonObject
            ?? throw new ToolInputException("FeatBit returned no data.", raw);
    }

    private static JsonNode? ReadData(string raw)
    {
        try
        {
            return JsonNode.Parse(raw) is JsonObject root && root["success"]?.GetValueKind() == JsonValueKind.True
                ? root["data"]
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool Succeeded(string raw)
    {
        try
        {
            return JsonNode.Parse(raw) is JsonObject root && root["success"]?.GetValueKind() == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string Text(JsonNode? node, string property)
        => node is JsonObject obj ? Scalar(obj[property]) ?? string.Empty : string.Empty;

    private static bool Flag(JsonNode? node, string property)
        => node is JsonObject obj && obj[property]?.GetValueKind() == JsonValueKind.True;

    private static JsonArray List(JsonNode? node, string property)
        => node is JsonObject obj && obj[property] is JsonArray array ? array : [];

    private static List<string> Strings(JsonNode? node, string property)
        => List(node, property).Select(Scalar).OfType<string>().ToList();

    private static string? Scalar(JsonNode? node) => node?.GetValueKind() switch
    {
        null or JsonValueKind.Null => null,
        JsonValueKind.String => node.GetValue<string>(),
        _ => node.ToJsonString()
    };

    private static JsonArray ToJsonArray(IEnumerable<string> values)
        => new(values.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());

    private static string[] RequireKeys(string? value, string parameterName)
    {
        var keys = SplitCommaSeparated(value).Distinct(StringComparer.Ordinal).ToArray();
        return keys.Length > 0 ? keys : throw new ToolInputException($"{parameterName} must contain at least one key.");
    }

    // === Variations ===

    private static JsonArray ParseVariations(string json, string variationType)
    {
        if (JsonNode.Parse(json) is not JsonArray { Count: > 0 } source)
            throw new ToolInputException("variations must be a non-empty JSON array.");

        var result = new JsonArray();
        foreach (var item in source)
        {
            if (item is not JsonObject variation || variation["value"] is not { } valueNode)
                throw new ToolInputException("Every variation needs a value.");

            var value = Scalar(valueNode)!;
            EnsureValueMatchesType(value, variationType);

            var name = Text(variation, "name");
            var id = Text(variation, "id");
            result.Add(new JsonObject
            {
                ["id"] = string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString() : id,
                ["name"] = string.IsNullOrWhiteSpace(name) ? value : name,
                ["value"] = value
            });
        }

        if (result.Select(variation => Text(variation, "id")).Distinct().Count() != result.Count)
            throw new ToolInputException("Variation ids must be unique.");

        return result;
    }

    private static void EnsureValueMatchesType(string value, string variationType)
    {
        var valid = variationType switch
        {
            "boolean" => value is "true" or "false",
            "number" => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                && double.IsFinite(number),
            "json" => IsJson(value),
            _ => true
        };

        if (!valid)
            throw new ToolInputException($"Value '{value}' is not a valid {variationType}.");
    }

    private static bool IsJson(string value)
    {
        try
        {
            using var _ = JsonDocument.Parse(value);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Accepts a variation id, name or value. Id wins, then name, then value.</summary>
    private static string ResolveVariationId(JsonArray variations, string reference)
    {
        if (string.IsNullOrWhiteSpace(reference))
            throw new ToolInputException("A variation is required.");

        foreach (var property in new[] { "id", "name", "value" })
        {
            var matches = variations
                .Where(variation => string.Equals(Text(variation, property), reference, StringComparison.OrdinalIgnoreCase))
                .Select(variation => Text(variation, "id"))
                .ToArray();

            if (matches.Length == 1)
                return matches[0];
            if (matches.Length > 1)
                throw new ToolInputException($"More than one variation has the {property} '{reference}'. Use the variation id.");
        }

        var known = string.Join(", ", variations.Select(v => $"{Text(v, "name")} = {Text(v, "value")}"));
        throw new ToolInputException($"Variation '{reference}' was not found. Available: {known}.");
    }

    // === Flag targeting ===

    private static string FlagPath(string envId, string key)
        => $"/api/v1/envs/{Uri.EscapeDataString(envId)}/feature-flags/{Uri.EscapeDataString(key)}";

    private static JsonObject TargetingOf(JsonObject flag) => new()
    {
        ["disabledVariationId"] = Text(flag, "disabledVariationId"),
        ["targetUsers"] = List(flag, "targetUsers").DeepClone(),
        ["rules"] = List(flag, "rules").DeepClone(),
        ["fallthrough"] = flag["fallthrough"]?.DeepClone(),
        ["exptIncludeAllTargets"] = Flag(flag, "exptIncludeAllTargets")
    };

    /// <summary>
    /// Reads the flag, lets <paramref name="change"/> edit its targeting and saves it with the revision
    /// that was read, so a concurrent edit is rejected by FeatBit instead of being overwritten.
    /// </summary>
    private Task<string> ChangeTargetingAsync(string envId, string key, string? comment, Action<JsonObject, JsonObject> change)
        => GuardAsync(async () =>
        {
            var flag = await GetDataAsync(FlagPath(envId, key));
            var targeting = TargetingOf(flag);
            change(flag, targeting);

            var raw = await _apiClient.PutAsync(
                $"{FlagPath(envId, key)}/targeting",
                new JsonObject
                {
                    ["revision"] = Text(flag, "revision"),
                    ["targeting"] = targeting,
                    ["comment"] = comment ?? string.Empty
                }.ToJsonString());

            if (!Succeeded(raw))
                return raw;

            var isEnabled = Flag(flag, "isEnabled");
            return new JsonObject
            {
                ["success"] = true,
                ["data"] = new JsonObject
                {
                    ["key"] = Text(flag, "key"),
                    ["isEnabled"] = isEnabled,
                    ["variations"] = List(flag, "variations").DeepClone(),
                    ["targeting"] = targeting.DeepClone()
                },
                ["note"] = isEnabled
                    ? null
                    : "The flag is disabled, so everyone still gets the disabled variation. The new targeting applies once the flag is enabled."
            }.ToJsonString();
        });

    private static void RemoveTargetUsers(JsonObject targeting, IReadOnlyCollection<string> userKeys)
    {
        var kept = new JsonArray();
        foreach (var group in List(targeting, "targetUsers"))
        {
            var keys = Strings(group, "keyIds").Except(userKeys).ToArray();
            if (keys.Length > 0)
                kept.Add(new JsonObject { ["variationId"] = Text(group, "variationId"), ["keyIds"] = ToJsonArray(keys) });
        }

        targeting["targetUsers"] = kept;
    }

    private static JsonArray ServeSingle(string variationId)
        => [new JsonObject { ["id"] = variationId, ["rollout"] = new JsonArray(0, 1), ["exptRollout"] = 1 }];

    private static JsonArray ParseRules(string json, JsonArray variations)
    {
        if (JsonNode.Parse(json) is not JsonArray source)
            throw new ToolInputException("rules must be a JSON array.");

        var result = new JsonArray();
        foreach (var item in source)
        {
            if (item is not JsonObject rule)
                throw new ToolInputException("Every rule must be a JSON object.");

            var name = Text(rule, "name");
            var id = Text(rule, "id");
            result.Add(new JsonObject
            {
                ["id"] = string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString() : id,
                ["name"] = string.IsNullOrWhiteSpace(name) ? $"Rule {result.Count + 1}" : name,
                ["dispatchKey"] = Scalar(rule["dispatchKey"]),
                ["includedInExpt"] = Flag(rule, "includedInExpt"),
                ["conditions"] = ParseConditions(rule, allowSegments: true),
                ["variations"] = ParseServe(rule, variations)
            });
        }

        return result;
    }

    private static JsonArray ParseServe(JsonObject rule, JsonArray variations)
    {
        // rules read from get_feature_flag already carry served variations and are sent back untouched
        if (rule["variations"] is JsonArray { Count: > 0 } served)
            return (JsonArray)served.DeepClone();

        if (Scalar(rule["variation"]) is { } single)
            return ServeSingle(ResolveVariationId(variations, single));

        if (rule["rollout"] is not JsonArray { Count: > 0 } rollout)
            throw new ToolInputException("Every rule needs a variation, or a rollout with percentages.");

        var parts = rollout
            .Select(part => (
                Id: ResolveVariationId(variations, Text(part, "variation")),
                Percentage: part?["percentage"]?.GetValueKind() == JsonValueKind.Number
                    ? part["percentage"]!.GetValue<double>()
                    : throw new ToolInputException("Every rollout item needs a numeric percentage.")))
            .ToArray();

        if (parts.Any(part => part.Percentage < 0) || Math.Abs(parts.Sum(part => part.Percentage) - 100) > 0.01)
            throw new ToolInputException("Rollout percentages must be non-negative and sum to 100.");

        var result = new JsonArray();
        var start = 0d;
        for (var i = 0; i < parts.Length; i++)
        {
            var end = i == parts.Length - 1 ? 1d : Math.Min(1d, Math.Round(start + parts[i].Percentage / 100, 4));
            result.Add(new JsonObject
            {
                ["id"] = parts[i].Id,
                ["rollout"] = new JsonArray(start, end),
                ["exptRollout"] = 1
            });
            start = end;
        }

        return result;
    }

    private static JsonArray ParseConditions(JsonObject rule, bool allowSegments)
    {
        if (rule["conditions"] is not JsonArray { Count: > 0 } source)
            throw new ToolInputException("Every rule needs at least one condition.");

        var result = new JsonArray();
        foreach (var condition in source)
        {
            var property = Text(condition, "property");
            var op = Text(condition, "op");
            var isSegment = property is InSegment or NotInSegment;

            if (string.IsNullOrWhiteSpace(property))
                throw new ToolInputException("Every condition needs a property.");
            if (isSegment && !allowSegments)
                throw new ToolInputException("Segment rules cannot refer to other segments.");
            if (!isSegment && !ConditionOperators.Contains(op))
                throw new ToolInputException($"Unknown operator '{op}'. Use one of: {string.Join(", ", ConditionOperators)}.");

            var id = Text(condition, "id");
            result.Add(new JsonObject
            {
                ["id"] = string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString() : id,
                ["property"] = property,
                ["op"] = op,
                ["value"] = op is "IsTrue" or "IsFalse" ? op : Scalar(condition?["value"]) ?? string.Empty
            });
        }

        return result;
    }
}
