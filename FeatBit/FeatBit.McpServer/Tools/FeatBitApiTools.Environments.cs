using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Server;

namespace FeatBit.McpServer.Tools;

public partial class FeatBitApiTools
{
    // === Environment Management ===

    [McpServerTool]
    [Description("Create an environment under a project with the given name, immutable key, and optional description.")]
    public Task<string> CreateEnvironment(
        [Description("The unique identifier (UUID) of the parent project")]
        string projectId,
        [Description("The display name of the environment")]
        string name,
        [Description("The unique, immutable key of the environment within the project")]
        string key,
        [Description("Optional description of the environment; defaults to an empty string")]
        string? description = null)
        => _apiClient.PostAsync(
            $"/api/v1/projects/{Uri.EscapeDataString(projectId)}/envs",
            JsonSerializer.Serialize(new
            {
                name,
                key,
                description = description ?? string.Empty
            }));

    [McpServerTool(ReadOnly = true)]
    [Description("Get one environment with its settings and credentials (Server Key, Client Key).")]
    public Task<string> GetEnvironment(
        [Description("The unique identifier (UUID) of the parent project")]
        string projectId,
        [Description("The environment ID (UUID)")]
        string envId)
        => _apiClient.GetAsync(EnvironmentPath(projectId, envId));

    [McpServerTool(Destructive = false, Idempotent = true)]
    [Description("Rename an environment or change its description. Omitted fields stay as they are. The key, secrets and settings are not affected.")]
    public Task<string> UpdateEnvironment(
        [Description("The unique identifier (UUID) of the parent project")]
        string projectId,
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("New display name; omit to keep the current one")]
        string? name = null,
        [Description("New description; an empty string clears it, omit to keep the current one")]
        string? description = null)
        => GuardAsync(async () =>
        {
            if (name is null && description is null)
                throw new ToolInputException("Nothing to change: pass name or description.");

            var environment = await GetDataAsync(EnvironmentPath(projectId, envId));
            return await _apiClient.PutAsync(
                EnvironmentPath(projectId, envId),
                JsonSerializer.Serialize(new
                {
                    name = name ?? Text(environment, "name"),
                    description = description ?? Text(environment, "description")
                }));
        });

    [McpServerTool(Destructive = true)]
    [Description(
        "PERMANENTLY delete an environment with all its feature flags, segments and keys. This cannot be undone, and " +
        "applications using its keys stop receiving flags. Ask the user before calling this tool.")]
    public Task<string> DeleteEnvironment(
        [Description("The unique identifier (UUID) of the parent project")]
        string projectId,
        [Description("The environment ID (UUID)")]
        string envId,
        [Description("Confirmation: the exact key of the environment")]
        string confirmKey)
        => GuardAsync(async () =>
        {
            var project = await GetDataAsync(ProjectPath(projectId));
            EnsureConfirmed(Text(FindEnvironment(project, envId), "key"), confirmKey, "environment");
            return await _apiClient.DeleteAsync(EnvironmentPath(projectId, envId));
        });

    private static string EnvironmentPath(string projectId, string envId)
        => $"{ProjectPath(projectId)}/envs/{Uri.EscapeDataString(envId)}";

    private static JsonNode FindEnvironment(JsonObject project, string envId)
        => List(project, "environments")
               .FirstOrDefault(env => string.Equals(Text(env, "id"), envId, StringComparison.OrdinalIgnoreCase))
           ?? throw new ToolInputException("The environment does not belong to this project.");
}
