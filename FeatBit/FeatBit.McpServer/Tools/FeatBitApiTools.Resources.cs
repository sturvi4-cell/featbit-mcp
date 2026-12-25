using System.ComponentModel;
using ModelContextProtocol.Server;

namespace FeatBit.McpServer.Tools;

public partial class FeatBitApiTools
{
    [McpServerTool(ReadOnly = true)]
    [Description(
        "Read organization and experimentation data that has no dedicated tool. Read-only. " +
        "Organization resources: members, groups, policies, audit-logs (changes of members, groups and policies; pass the organization ID as id). " +
        "Environment resources, envId is required: experiments, experiment-layers, experiment-metrics.")]
    public Task<string> GetResources(
        [Description("members, groups, policies, audit-logs, experiments, experiment-layers or experiment-metrics")]
        string resource,
        [Description("The environment ID (UUID); required for experiment resources only")]
        string? envId = null,
        [Description("Return one member, group, policy or experiment by its ID (UUID) instead of the list. For audit-logs: the organization ID, required")]
        string? id = null,
        [Description("Filter the list by text")]
        string? search = null,
        [Description("Page index, 0-based")]
        int pageIndex = 0,
        [Description("Page size")]
        int pageSize = 50)
        => GuardAsync(() =>
        {
            var (searchParameter, inEnvironment, hasDetails) = resource switch
            {
                "members" => ("SearchText", false, true),
                "groups" or "policies" => ("Name", false, true),
                "audit-logs" => ("Query", false, false),
                "experiments" => ("Name", true, true),
                "experiment-layers" or "experiment-metrics" => ("SearchText", true, false),
                _ => throw new ToolInputException($"Unknown resource '{resource}'.")
            };

            if (inEnvironment && string.IsNullOrWhiteSpace(envId))
                throw new ToolInputException($"envId is required for {resource}.");
            if (resource == "audit-logs" && string.IsNullOrWhiteSpace(id))
                throw new ToolInputException("Pass the organization ID as id for audit-logs.");
            if (resource != "audit-logs" && !hasDetails && !string.IsNullOrWhiteSpace(id))
                throw new ToolInputException($"{resource} cannot be read by id.");

            var path = inEnvironment ? $"/api/v1/envs/{Uri.EscapeDataString(envId!)}/{resource}" : $"/api/v1/{resource}";
            if (hasDetails && !string.IsNullOrWhiteSpace(id))
                return _apiClient.GetAsync($"{path}/{Uri.EscapeDataString(id)}");

            var filter = string.IsNullOrWhiteSpace(search)
                ? string.Empty
                : $"&{searchParameter}={Uri.EscapeDataString(search)}";
            if (resource == "audit-logs")
                filter += $"&Scope=Organization&ScopeId={Uri.EscapeDataString(id!)}";
            return _apiClient.GetAsync($"{path}?PageIndex={pageIndex}&PageSize={pageSize}{filter}");
        });
}
