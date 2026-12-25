using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Server;

namespace FeatBit.McpServer.Tools;

public partial class FeatBitApiTools
{
    // === Feature Flag Targeting ===

    [McpServerTool(Destructive = false, Idempotent = true)]
    [Description(
        "Serve a chosen variation of a feature flag to specific users. " +
        "Users already targeted with another variation are moved to the new one; everyone else is unaffected. " +
        "To turn a feature on for one person only: target that user with the 'on' variation, make the default rollout " +
        "100% of the 'off' variation with UpdateFeatureFlagRollout, then enable the flag with ToggleFeatureFlag.")]
    public Task<string> AddFlagTargetUsers(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The feature flag key")]
        string key,
        [Description("Comma-separated user keys, exactly as the application sends them to FeatBit")]
        string userKeys,
        [Description("The variation to serve: its id, name or value, e.g. 'true'")]
        string variation,
        [Description("Optional comment for the audit log")]
        string? comment = null)
        => ChangeTargetingAsync(envId, key, comment, (flag, targeting) =>
        {
            var keys = RequireKeys(userKeys, nameof(userKeys));
            var variationId = ResolveVariationId(List(flag, "variations"), variation);

            RemoveTargetUsers(targeting, keys);
            var groups = List(targeting, "targetUsers");
            if (groups.FirstOrDefault(group => Text(group, "variationId") == variationId) is JsonObject group)
                group["keyIds"] = ToJsonArray(Strings(group, "keyIds").Concat(keys));
            else
                groups.Add(new JsonObject { ["variationId"] = variationId, ["keyIds"] = ToJsonArray(keys) });
        });

    [McpServerTool(Destructive = false, Idempotent = true)]
    [Description("Stop targeting specific users individually. They fall back to the flag's rules and default rollout.")]
    public Task<string> RemoveFlagTargetUsers(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The feature flag key")]
        string key,
        [Description("Comma-separated user keys to remove from individual targeting")]
        string userKeys,
        [Description("Optional comment for the audit log")]
        string? comment = null)
        => ChangeTargetingAsync(envId, key, comment, (_, targeting) =>
            RemoveTargetUsers(targeting, RequireKeys(userKeys, nameof(userKeys))));

    [McpServerTool(Destructive = true, Idempotent = true)]
    [Description(
        "Replace ALL targeting rules of a feature flag. Rules are checked top to bottom, the first match wins. " +
        "To keep existing rules, read them with GetFeatureFlag and pass them back together with the new ones. Pass [] to remove every rule. " +
        "Rule: {\"name\":\"Beta\",\"conditions\":[{\"property\":\"email\",\"op\":\"EndsWith\",\"value\":\"@example.com\"}],\"variation\":\"true\"}. " +
        "Instead of variation a rule may have \"rollout\":[{\"variation\":\"true\",\"percentage\":20},{\"variation\":\"false\",\"percentage\":80}]. " +
        "Built-in properties are keyId and name. For a segment use property 'User is in segment' or 'User is not in segment' " +
        "with a value that is an array of segment ids and no op. " +
        "Operators: Equal, NotEqual, Contains, NotContain, StartsWith, EndsWith, IsOneOf, NotOneOf (value is an array), " +
        "MatchRegex, NotMatchRegex, IsTrue, IsFalse, LessThan, LessEqualThan, BiggerThan, BiggerEqualThan, " +
        "SemVerIsOneOf, SemVerNotOneOf, SemVerLessThan, SemVerLessEqualThan, SemVerBiggerThan, SemVerBiggerEqualThan.")]
    public Task<string> SetFeatureFlagRules(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The feature flag key")]
        string key,
        [Description("JSON array with the complete list of rules")]
        string rules,
        [Description("Optional comment for the audit log")]
        string? comment = null)
        => ChangeTargetingAsync(envId, key, comment, (flag, targeting) =>
            targeting["rules"] = ParseRules(rules, List(flag, "variations")));

    // === Feature Flag Settings ===

    [McpServerTool(Destructive = false, Idempotent = true)]
    [Description("Change the display name, description or tags of a feature flag. Omitted fields stay as they are. The key cannot be changed.")]
    public Task<string> UpdateFeatureFlagInfo(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The feature flag key")]
        string key,
        [Description("New display name; omit to keep the current one")]
        string? name = null,
        [Description("New description; an empty string clears it, omit to keep the current one")]
        string? description = null,
        [Description("Comma-separated complete list of tags; an empty string removes all tags, omit to keep the current ones")]
        string? tags = null)
        => GuardAsync(async () =>
        {
            var flag = await GetDataAsync(FlagPath(envId, key));
            return await _apiClient.PutAsync($"{FlagPath(envId, key)}/general", GeneralPayload(flag, name, description, tags));
        });

    [McpServerTool(Destructive = true, Idempotent = true)]
    [Description(
        "Replace the variations (possible values) of a feature flag. Pass the complete list. " +
        "Keep the id of every variation you want to preserve; items without an id become new variations. " +
        "A variation that is still served by the off state, a targeted user, a rule or the default rollout cannot be removed.")]
    public Task<string> UpdateFeatureFlagVariations(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The feature flag key")]
        string key,
        [Description("JSON array: [{\"id\":\"<existing uuid>\",\"name\":\"Blue\",\"value\":\"blue\"},{\"name\":\"Red\",\"value\":\"red\"}]")]
        string variations,
        [Description("Optional comment for the audit log")]
        string? comment = null)
        => GuardAsync(async () =>
        {
            var flag = await GetDataAsync(FlagPath(envId, key));
            var updated = ParseVariations(variations, Text(flag, "variationType"));
            var updatedIds = updated.Select(variation => Text(variation, "id")).ToHashSet();

            var removedInUse = List(flag, "variations")
                .Where(variation => !updatedIds.Contains(Text(variation, "id")))
                .Where(variation => ServedVariationIds(flag).Contains(Text(variation, "id")))
                .Select(variation => Text(variation, "name"))
                .ToArray();
            if (removedInUse.Length > 0)
                throw new ToolInputException($"Still in use and cannot be removed: {string.Join(", ", removedInUse)}. Nothing was changed.");

            return await _apiClient.PutAsync(
                $"{FlagPath(envId, key)}/variations",
                new JsonObject
                {
                    ["revision"] = Text(flag, "revision"),
                    ["variations"] = updated,
                    ["comment"] = comment ?? string.Empty
                }.ToJsonString());
        });

    [McpServerTool(Destructive = false, Idempotent = true)]
    [Description("Choose which variation is served to everyone while the feature flag is disabled.")]
    public Task<string> SetFeatureFlagOffVariation(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The feature flag key")]
        string key,
        [Description("The variation to serve: its id, name or value")]
        string variation,
        [Description("Optional comment for the audit log")]
        string? comment = null)
        => GuardAsync(async () =>
        {
            var flag = await GetDataAsync(FlagPath(envId, key));
            return await _apiClient.PutAsync(
                $"{FlagPath(envId, key)}/off-variation",
                new JsonObject
                {
                    ["revision"] = Text(flag, "revision"),
                    ["offVariationId"] = ResolveVariationId(List(flag, "variations"), variation),
                    ["comment"] = comment ?? string.Empty
                }.ToJsonString());
        });

    [McpServerTool(Destructive = false, Idempotent = true)]
    [Description("Turn collection of evaluation insights for a feature flag on or off. It does not change what users receive.")]
    public Task<string> SetFeatureFlagInsights(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The feature flag key")]
        string key,
        [Description("true to collect insights, false to stop")]
        bool enabled)
        => _apiClient.PutAsync(
            $"{FlagPath(envId, key)}/insight-collection",
            JsonSerializer.Serialize(new { enabled }));

    [McpServerTool(Destructive = false)]
    [Description("Create a copy of a feature flag in the same environment under a new key.")]
    public Task<string> CloneFeatureFlag(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The key of the feature flag to copy")]
        string key,
        [Description("The key of the new feature flag")]
        string newKey,
        [Description("The display name of the new feature flag")]
        string newName,
        [Description("Optional description of the new feature flag; the original one is used when omitted")]
        string? description = null)
        => GuardAsync(async () =>
        {
            var flag = await GetDataAsync(FlagPath(envId, key));
            return await _apiClient.PostAsync(
                $"/api/v1/envs/{Uri.EscapeDataString(envId)}/feature-flags/clone/{Uri.EscapeDataString(key)}",
                new JsonObject
                {
                    ["name"] = newName,
                    ["key"] = newKey,
                    ["description"] = description ?? Text(flag, "description"),
                    ["tags"] = List(flag, "tags").DeepClone()
                }.ToJsonString());
        });

    [McpServerTool(Destructive = false, Idempotent = true)]
    [Description("Restore an archived feature flag.")]
    public Task<string> RestoreFeatureFlag(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The feature flag key")]
        string key)
        => _apiClient.PutAsync($"{FlagPath(envId, key)}/restore");

    [McpServerTool(Destructive = true)]
    [Description(
        "PERMANENTLY delete a feature flag. This cannot be undone. The flag must be archived first. " +
        "Ask the user before calling this tool.")]
    public Task<string> DeleteFeatureFlag(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The feature flag key")]
        string key,
        [Description("Confirmation: the exact key of the feature flag, repeated")]
        string confirmKey)
        => GuardAsync(async () =>
        {
            var flag = await GetDataAsync(FlagPath(envId, key));
            EnsureConfirmed(Text(flag, "key"), confirmKey, "feature flag");
            if (!Flag(flag, "isArchived"))
                throw new ToolInputException("The feature flag is not archived. Archive it first. Nothing was deleted.");

            return await _apiClient.DeleteAsync(FlagPath(envId, key));
        });

    [McpServerTool(ReadOnly = true)]
    [Description("List all tags used by feature flags in an environment.")]
    public Task<string> GetFeatureFlagTags(
        [Description("The environment ID (UUID)")]
        string envId)
        => _apiClient.GetAsync($"/api/v1/envs/{Uri.EscapeDataString(envId)}/feature-flags/all-tags");

    [McpServerTool(ReadOnly = true)]
    [Description("List scheduled changes and change requests waiting to be applied to a feature flag.")]
    public Task<string> GetFeatureFlagPendingChanges(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The feature flag key")]
        string key)
        => _apiClient.GetAsync($"{FlagPath(envId, key)}/pending-changes");

    private static HashSet<string> ServedVariationIds(JsonObject flag)
    {
        var served = List(flag, "rules").SelectMany(rule => List(rule, "variations"))
            .Concat(List(flag["fallthrough"], "variations"))
            .Select(variation => Text(variation, "id"));

        return List(flag, "targetUsers")
            .Where(group => List(group, "keyIds").Count > 0)
            .Select(group => Text(group, "variationId"))
            .Concat(served)
            .Append(Text(flag, "disabledVariationId"))
            .ToHashSet();
    }

    private static string GeneralPayload(JsonObject current, string? name, string? description, string? tags)
    {
        if (name is null && description is null && tags is null)
            throw new ToolInputException("Nothing to change: pass name, description or tags.");

        return new JsonObject
        {
            ["name"] = name ?? Text(current, "name"),
            ["description"] = description ?? Text(current, "description"),
            ["tags"] = tags is null ? List(current, "tags").DeepClone() : ToJsonArray(SplitCommaSeparated(tags))
        }.ToJsonString();
    }

    private static void EnsureConfirmed(string actualKey, string confirmKey, string resource)
    {
        if (actualKey.Length == 0 || !string.Equals(actualKey, confirmKey, StringComparison.Ordinal))
            throw new ToolInputException($"confirmKey does not match the key of this {resource}. Nothing was deleted.");
    }
}
