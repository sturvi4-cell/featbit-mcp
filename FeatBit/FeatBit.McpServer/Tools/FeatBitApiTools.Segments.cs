using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Server;

namespace FeatBit.McpServer.Tools;

public partial class FeatBitApiTools
{
    // === Segment Management ===

    [McpServerTool(ReadOnly = true)]
    [Description("List user segments in an environment.")]
    public Task<string> GetSegments(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("Filter by segment name (partial match)")]
        string? name = null,
        [Description("true = archived segments only; omit or false = active segments only")]
        bool isArchived = false,
        [Description("Page index, 0-based")]
        int pageIndex = 0,
        [Description("Page size")]
        int pageSize = 50)
    {
        var nameFilter = string.IsNullOrWhiteSpace(name) ? string.Empty : $"&Name={Uri.EscapeDataString(name)}";
        return _apiClient.GetAsync(
            $"{SegmentsPath(envId)}?IsArchived={(isArchived ? "true" : "false")}&PageIndex={pageIndex}&PageSize={pageSize}{nameFilter}");
    }

    [McpServerTool(ReadOnly = true)]
    [Description("Get one segment with its included users, excluded users and rules.")]
    public Task<string> GetSegment(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The segment ID (UUID)")]
        string segmentId)
        => _apiClient.GetAsync(SegmentPath(envId, segmentId));

    [McpServerTool(ReadOnly = true)]
    [Description("List feature flags whose targeting rules use a segment.")]
    public Task<string> GetSegmentFlagReferences(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The segment ID (UUID)")]
        string segmentId)
        => _apiClient.GetAsync($"{SegmentPath(envId, segmentId)}/flag-references");

    [McpServerTool(ReadOnly = true)]
    [Description("List all tags used by segments in an environment.")]
    public Task<string> GetSegmentTags(
        [Description("The environment ID (UUID)")]
        string envId)
        => _apiClient.GetAsync($"{SegmentsPath(envId)}/all-tags");

    [McpServerTool(Destructive = false)]
    [Description("Create an empty segment in one environment. Add users with UpdateSegmentUsers and rules with SetSegmentRules.")]
    public Task<string> CreateSegment(
        [Description("The project ID (UUID)")]
        string projectId,
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The display name of the segment")]
        string name,
        [Description("The unique key of the segment: letters, digits, dot, underscore, hyphen")]
        string key,
        [Description("Optional description")]
        string? description = null,
        [Description(
            "The organization key, shown in FeatBit under Organization settings. " +
            "May be omitted when the environment already has a segment, active or archived.")]
        string? organizationKey = null)
        => GuardAsync(async () =>
        {
            var project = await GetDataAsync(ProjectPath(projectId));
            var environment = FindEnvironment(project, envId);
            var orgKey = string.IsNullOrWhiteSpace(organizationKey)
                ? await FindOrganizationKeyAsync(envId)
                : organizationKey.Trim();

            return await _apiClient.PostAsync(
                SegmentsPath(envId),
                JsonSerializer.Serialize(new
                {
                    type = "environment-specific",
                    name,
                    key,
                    description = description ?? string.Empty,
                    scopes = new[]
                    {
                        $"organization/{orgKey}:project/{Text(project, "key")}:env/{Text(environment, "key")}"
                    }
                }));
        });

    [McpServerTool(Destructive = false, Idempotent = true)]
    [Description("Change the display name, description or tags of a segment. Omitted fields stay as they are. The key cannot be changed.")]
    public Task<string> UpdateSegmentInfo(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The segment ID (UUID)")]
        string segmentId,
        [Description("New display name; omit to keep the current one")]
        string? name = null,
        [Description("New description; an empty string clears it, omit to keep the current one")]
        string? description = null,
        [Description("Comma-separated complete list of tags; an empty string removes all tags, omit to keep the current ones")]
        string? tags = null)
        => GuardAsync(async () =>
        {
            var segment = await GetDataAsync(SegmentPath(envId, segmentId));
            return await _apiClient.PutAsync(
                $"{SegmentPath(envId, segmentId)}/general",
                GeneralPayload(segment, name, description, tags));
        });

    [McpServerTool(Destructive = false, Idempotent = true)]
    [Description(
        "Include users in a segment, exclude them, or drop them from both lists. " +
        "Other users and the segment's rules are kept. This affects every flag that uses the segment.")]
    public Task<string> UpdateSegmentUsers(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The segment ID (UUID)")]
        string segmentId,
        [Description("Comma-separated user keys, exactly as the application sends them to FeatBit")]
        string userKeys,
        [Description("include = always in the segment, exclude = never in the segment, remove = drop from both lists")]
        string action)
        => ChangeSegmentTargetingAsync(envId, segmentId, targeting =>
        {
            if (action is not ("include" or "exclude" or "remove"))
                throw new ToolInputException("action must be include, exclude or remove.");

            var keys = RequireKeys(userKeys, nameof(userKeys));
            var included = Strings(targeting, "included").Except(keys);
            var excluded = Strings(targeting, "excluded").Except(keys);
            targeting["included"] = ToJsonArray(action == "include" ? included.Concat(keys) : included);
            targeting["excluded"] = ToJsonArray(action == "exclude" ? excluded.Concat(keys) : excluded);
        });

    [McpServerTool(Destructive = true, Idempotent = true)]
    [Description(
        "Replace ALL rules of a segment. A user matching any rule is in the segment; conditions inside a rule are combined with AND. " +
        "To keep existing rules, read them with GetSegment and pass them back together with the new ones. Pass [] to remove every rule. " +
        "Rule: {\"name\":\"Staff\",\"conditions\":[{\"property\":\"email\",\"op\":\"EndsWith\",\"value\":\"@example.com\"}]}. " +
        "Operators are the same as in SetFeatureFlagRules. This affects every flag that uses the segment.")]
    public Task<string> SetSegmentRules(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The segment ID (UUID)")]
        string segmentId,
        [Description("JSON array with the complete list of rules")]
        string rules)
        => ChangeSegmentTargetingAsync(envId, segmentId, targeting =>
        {
            if (JsonNode.Parse(rules) is not JsonArray source)
                throw new ToolInputException("rules must be a JSON array.");

            var parsed = new JsonArray();
            foreach (var item in source)
            {
                if (item is not JsonObject rule)
                    throw new ToolInputException("Every rule must be a JSON object.");

                var id = Text(rule, "id");
                var name = Text(rule, "name");
                parsed.Add(new JsonObject
                {
                    ["id"] = string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString() : id,
                    ["name"] = string.IsNullOrWhiteSpace(name) ? $"Rule {parsed.Count + 1}" : name,
                    ["conditions"] = ParseConditions(rule, allowSegments: false)
                });
            }

            targeting["rules"] = parsed;
        });

    [McpServerTool(Destructive = false, Idempotent = true)]
    [Description("Archive a segment. It can be restored later.")]
    public Task<string> ArchiveSegment(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The segment ID (UUID)")]
        string segmentId)
        => _apiClient.PutAsync($"{SegmentPath(envId, segmentId)}/archive");

    [McpServerTool(Destructive = false, Idempotent = true)]
    [Description("Restore an archived segment.")]
    public Task<string> RestoreSegment(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The segment ID (UUID)")]
        string segmentId)
        => _apiClient.PutAsync($"{SegmentPath(envId, segmentId)}/restore");

    [McpServerTool(Destructive = true)]
    [Description(
        "PERMANENTLY delete a segment. This cannot be undone. The segment must be archived and not used by any feature flag. " +
        "Ask the user before calling this tool.")]
    public Task<string> DeleteSegment(
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("The segment ID (UUID)")]
        string segmentId,
        [Description("Confirmation: the exact key of the segment")]
        string confirmKey)
        => GuardAsync(async () =>
        {
            var segment = await GetDataAsync(SegmentPath(envId, segmentId));
            EnsureConfirmed(Text(segment, "key"), confirmKey, "segment");
            if (!Flag(segment, "isArchived"))
                throw new ToolInputException("The segment is not archived. Archive it first. Nothing was deleted.");

            var raw = await _apiClient.GetAsync($"{SegmentPath(envId, segmentId)}/flag-references");
            if (ReadData(raw) is not JsonArray references)
                throw new ToolInputException("Could not check which flags use the segment.", raw);
            if (references.Count > 0)
                throw new ToolInputException(
                    $"The segment is used by: {string.Join(", ", references.Select(flag => Text(flag, "key")))}. Nothing was deleted.");

            return await _apiClient.DeleteAsync(SegmentPath(envId, segmentId));
        });

    private static string SegmentsPath(string envId) => $"/api/v1/envs/{Uri.EscapeDataString(envId)}/segments";

    private static string SegmentPath(string envId, string segmentId)
        => $"{SegmentsPath(envId)}/{Uri.EscapeDataString(segmentId)}";

    private Task<string> ChangeSegmentTargetingAsync(string envId, string segmentId, Action<JsonObject> change)
        => GuardAsync(async () =>
        {
            var segment = await GetDataAsync(SegmentPath(envId, segmentId));
            var targeting = new JsonObject
            {
                ["included"] = List(segment, "included").DeepClone(),
                ["excluded"] = List(segment, "excluded").DeepClone(),
                ["rules"] = List(segment, "rules").DeepClone()
            };
            change(targeting);

            return await _apiClient.PutAsync($"{SegmentPath(envId, segmentId)}/targeting", targeting.ToJsonString());
        });

    // The API does not expose the organization key to access tokens, but every segment scope contains it.
    private async Task<string> FindOrganizationKeyAsync(string envId)
    {
        foreach (var archived in new[] { "false", "true" })
        {
            var page = await GetDataAsync($"{SegmentsPath(envId)}?IsArchived={archived}&PageIndex=0&PageSize=1");
            var scope = List(page, "items").SelectMany(segment => Strings(segment, "scopes")).FirstOrDefault();
            if (scope?.Split(':')[0].Split('/') is ["organization", { Length: > 0 } key])
                return key;
        }

        throw new ToolInputException("Pass organizationKey: the environment has no segments to read it from.");
    }
}
