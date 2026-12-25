# MCP Tools and FeatBit REST API Reference

This document maps every tool exposed by `FeatBit.McpServer` to the FeatBit REST API request or requests it performs. It describes the current implementation; the FeatBit API's own authorization and validation rules still apply.

## Conventions

- C# methods use `PascalCase`; the MCP C# SDK exposes them to clients as `snake_case` names.
- Caller-provided string values used in paths and query strings are URI-encoded before they are sent upstream.
- `fetchAll` is handled inside the MCP server. It is never sent to the FeatBit API as a query parameter.
- Unless stated otherwise, request and response bodies are JSON.

## Base URLs and authentication

### Management API

All project, environment, feature flag, targeting, and audit-log requests use `FeatBitApi:BaseUrl` as their base URL. The default is:

```text
https://app-api.featbit.co
```

The MCP server forwards these incoming HTTP headers unchanged on every management API request:

| Incoming MCP header | Outgoing FeatBit header | Purpose |
|---|---|---|
| `Authorization` | `Authorization` | FeatBit access token or personal token |
| `Organization` | `Organization` | Organization context |
| `Workspace` | `Workspace` | Optional workspace context |

Credentials are request headers, not MCP tool parameters, and are not stored by the server.

### Evaluation API

`evaluate_feature_flags` uses `FeatBit:EventUri` as its base URL. The default is:

```text
https://app-eval.featbit.co
```

When `projectId` and `envId` are passed, the server reads the environment's server key through the management API and uses it as the `Authorization` header. The key is not returned or stored. Otherwise the server reads the incoming `X-FeatBit-Env-Secret` header and forwards its value as the outgoing `Authorization` header without adding a `Bearer` prefix.

## Tool inventory

| MCP tool | C# method | Purpose | FeatBit REST API request |
|---|---|---|---|
| `get_projects` | `GetProjects` | List projects in the current organization | `GET /api/v1/projects` |
| `create_project` | `CreateProject` | Create a project | `POST /api/v1/projects` |
| `get_project` | `GetProject` | Get one project, including its environments and credentials | `GET /api/v1/projects/{projectId}` |
| `create_environment` | `CreateEnvironment` | Create an environment under a project | `POST /api/v1/projects/{projectId}/envs` |
| `get_project_feature_flags` | `GetProjectFeatureFlags` | List flags across every environment in a project | `GET /api/v1/projects/{projectId}`, then `GET /api/v1/envs/{envId}/feature-flags` for each environment |
| `get_feature_flags` | `GetFeatureFlags` | List and filter flags in one environment | `GET /api/v1/envs/{envId}/feature-flags` |
| `get_feature_flag` | `GetFeatureFlag` | Get one flag by key | `GET /api/v1/envs/{envId}/feature-flags/{key}` |
| `create_feature_flag` | `CreateFeatureFlag` | Create a disabled flag: Boolean by default, or string, number or JSON with custom variations | `POST /api/v1/envs/{envId}/feature-flags` |
| `toggle_feature_flag` | `ToggleFeatureFlag` | Enable or disable a flag | `PUT /api/v1/envs/{envId}/feature-flags/{key}/toggle/{status}` |
| `archive_feature_flag` | `ArchiveFeatureFlag` | Archive a flag | `PUT /api/v1/envs/{envId}/feature-flags/{key}/archive` |
| `update_feature_flag_rollout` | `UpdateFeatureFlagRollout` | Replace the flag's default rollout (`fallthrough`) | `PATCH /api/v1/envs/{envId}/feature-flags/{key}` |
| `get_audit_logs` | `GetAuditLogs` | Search environment audit logs | `GET /api/v1/envs/{envId}/audit-logs` |
| `get_feature_flag_audit_logs` | `GetFeatureFlagAuditLogs` | Search audit logs for one feature flag | Optional flag lookup, followed by `GET /api/v1/envs/{envId}/audit-logs` |
| `evaluate_feature_flags` | `EvaluateFeatureFlags` | Evaluate flags for an end user | `POST {FeatBit:EventUri}/api/public/featureflag/evaluate` |
| `update_project` | `UpdateProject` | Rename a project | `PUT /api/v1/projects/{projectId}` |
| `delete_project` | `DeleteProject` | Permanently delete a project (`confirmKey` required) | `GET, then DELETE /api/v1/projects/{projectId}` |
| `get_environment` | `GetEnvironment` | Get one environment with settings and credentials | `GET /api/v1/projects/{projectId}/envs/{envId}` |
| `update_environment` | `UpdateEnvironment` | Rename an environment or change its description | `GET, then PUT /api/v1/projects/{projectId}/envs/{envId}` |
| `delete_environment` | `DeleteEnvironment` | Permanently delete an environment (`confirmKey` required) | `GET /api/v1/projects/{projectId}, then DELETE /api/v1/projects/{projectId}/envs/{envId}` |
| `add_flag_target_users` | `AddFlagTargetUsers` | Serve a variation to specific users | `GET /api/v1/envs/{envId}/feature-flags/{key}, then PUT /api/v1/envs/{envId}/feature-flags/{key}/targeting` |
| `remove_flag_target_users` | `RemoveFlagTargetUsers` | Stop targeting specific users | `GET /api/v1/envs/{envId}/feature-flags/{key}, then PUT /api/v1/envs/{envId}/feature-flags/{key}/targeting` |
| `set_feature_flag_rules` | `SetFeatureFlagRules` | Replace all targeting rules | `GET /api/v1/envs/{envId}/feature-flags/{key}, then PUT /api/v1/envs/{envId}/feature-flags/{key}/targeting` |
| `update_feature_flag_info` | `UpdateFeatureFlagInfo` | Change name, description or tags | `GET /api/v1/envs/{envId}/feature-flags/{key}, then PUT /api/v1/envs/{envId}/feature-flags/{key}/general` |
| `update_feature_flag_variations` | `UpdateFeatureFlagVariations` | Replace variations; a variation still in use cannot be removed | `GET /api/v1/envs/{envId}/feature-flags/{key}, then PUT /api/v1/envs/{envId}/feature-flags/{key}/variations` |
| `set_feature_flag_off_variation` | `SetFeatureFlagOffVariation` | Choose the variation served while the flag is disabled | `GET /api/v1/envs/{envId}/feature-flags/{key}, then PUT /api/v1/envs/{envId}/feature-flags/{key}/off-variation` |
| `set_feature_flag_insights` | `SetFeatureFlagInsights` | Turn insight collection on or off | `PUT /api/v1/envs/{envId}/feature-flags/{key}/insight-collection` |
| `clone_feature_flag` | `CloneFeatureFlag` | Copy a flag within the environment | `GET /api/v1/envs/{envId}/feature-flags/{key}, then POST /api/v1/envs/{envId}/feature-flags/clone/{key}` |
| `restore_feature_flag` | `RestoreFeatureFlag` | Restore an archived flag | `PUT /api/v1/envs/{envId}/feature-flags/{key}/restore` |
| `delete_feature_flag` | `DeleteFeatureFlag` | Permanently delete an archived flag (`confirmKey` required) | `GET, then DELETE /api/v1/envs/{envId}/feature-flags/{key}` |
| `get_feature_flag_tags` | `GetFeatureFlagTags` | List flag tags | `GET /api/v1/envs/{envId}/feature-flags/all-tags` |
| `get_feature_flag_pending_changes` | `GetFeatureFlagPendingChanges` | List pending changes | `GET /api/v1/envs/{envId}/feature-flags/{key}/pending-changes` |
| `get_segments` | `GetSegments` | List segments | `GET /api/v1/envs/{envId}/segments` |
| `get_segment` | `GetSegment` | Get one segment | `GET /api/v1/envs/{envId}/segments/{segmentId}` |
| `get_segment_flag_references` | `GetSegmentFlagReferences` | List flags using a segment | `GET /api/v1/envs/{envId}/segments/{segmentId}/flag-references` |
| `get_segment_tags` | `GetSegmentTags` | List segment tags | `GET /api/v1/envs/{envId}/segments/all-tags` |
| `create_segment` | `CreateSegment` | Create an environment segment | `GET /api/v1/projects/{projectId}, then POST /api/v1/envs/{envId}/segments` |
| `update_segment_info` | `UpdateSegmentInfo` | Change name, description or tags | `GET /api/v1/envs/{envId}/segments/{segmentId}, then PUT /api/v1/envs/{envId}/segments/{segmentId}/general` |
| `update_segment_users` | `UpdateSegmentUsers` | Include, exclude or remove users | `GET /api/v1/envs/{envId}/segments/{segmentId}, then PUT /api/v1/envs/{envId}/segments/{segmentId}/targeting` |
| `set_segment_rules` | `SetSegmentRules` | Replace all segment rules | `GET /api/v1/envs/{envId}/segments/{segmentId}, then PUT /api/v1/envs/{envId}/segments/{segmentId}/targeting` |
| `archive_segment` | `ArchiveSegment` | Archive a segment | `PUT /api/v1/envs/{envId}/segments/{segmentId}/archive` |
| `restore_segment` | `RestoreSegment` | Restore a segment | `PUT /api/v1/envs/{envId}/segments/{segmentId}/restore` |
| `delete_segment` | `DeleteSegment` | Permanently delete an archived, unused segment (`confirmKey` required) | `GET /api/v1/envs/{envId}/segments/{segmentId} and its flag-references, then DELETE /api/v1/envs/{envId}/segments/{segmentId}` |
| `get_resources` | `GetResources` | Read members, groups, policies, organization audit logs and experiments | `GET /api/v1/{resource} or GET /api/v1/envs/{envId}/{resource}` |

This inventory includes every declared MCP tool.

## Safety rules

- `delete_*` tools are marked destructive and need `confirmKey`, the exact key of the resource. The tool reads the resource first and sends nothing when the key differs. Flags and segments must be archived; a segment used by a flag is refused.
- Tools that change targeting, variations or the off variation read the flag and send its `revision`, so FeatBit rejects the change if the flag was edited in between.
- `set_feature_flag_rules`, `set_segment_rules` and `update_feature_flag_variations` replace the whole list.

## Turning a flag on for one user

1. `add_flag_target_users` with the user key and the `true` variation.
2. `update_feature_flag_rollout` with 100% of the `false` variation.
3. `toggle_feature_flag` with `status` = `true`.
4. Check with `evaluate_feature_flags`, passing `projectId` and `envId`.

## Not available to access tokens

FeatBit does not accept access tokens for end users, insights, triggers, webhooks, relay proxies, copying flags between environments and access-token management, so this server has no tools for them.

## Project tools

### `get_projects`

Returns all projects visible under the authentication and organization context of the incoming MCP request.

```http
GET /api/v1/projects
```

### `create_project`

Creates a project with a display name and immutable key:

```http
POST /api/v1/projects
Content-Type: application/json
```

```json
{
  "name": "Checkout service",
  "key": "checkout-service"
}
```

The request is sent exactly once. The tool does not search for or adopt an existing project with the same key.
FeatBit can include server-created default environments in the created project response; use `get_project` to inspect the canonical environment list.

### `get_project`

Returns one project by ID, including the environments and credentials returned by FeatBit.

```http
GET /api/v1/projects/{projectId}
```

### `get_project_feature_flags`

This is a composite tool. It first retrieves the project:

```http
GET /api/v1/projects/{projectId}
```

It then reads the project's `environments` array and sends one flag-list request for each environment:

```http
GET /api/v1/envs/{envId}/feature-flags
```

The optional MCP parameters map to the environment requests as follows:

| MCP parameter | REST query parameter | Behavior |
|---|---|---|
| `name` | `Name` | Partial match against flag name or key |
| `tags` | Repeated `Tags` values | A comma-separated input is split and trimmed |
| `pageIndex` | `PageIndex` | Zero-based page index for every environment |
| `pageSize` | `PageSize` | Page size for every environment |
| `fetchAll` | Not sent | Repeats requests for every environment, starting at `pageIndex`, until the remaining pages are collected |

When `fetchAll` is `true`, the default page index is `0` and the default page size is `100` if they are omitted. The tool returns one aggregate object containing project metadata and a result for each environment.

## Environment tools

### `create_environment`

Creates an environment under an existing project:

```http
POST /api/v1/projects/{projectId}/envs
Content-Type: application/json
```

```json
{
  "name": "Staging",
  "key": "staging",
  "description": "Pre-production validation"
}
```

The environment key is immutable within its parent project. When `description` is omitted, the MCP server sends it as an empty string. Server-generated secrets and environment settings are not included in the request. The request is sent exactly once and does not adopt an existing environment with the same key.

## Feature flag tools

### `get_feature_flags`

```http
GET /api/v1/envs/{envId}/feature-flags
```

| MCP parameter | REST query parameter | Behavior |
|---|---|---|
| `name` | `Name` | Partial match against flag name or key |
| `tags` | Repeated `Tags` values | A comma-separated input is split and trimmed |
| `isEnabled` | `IsEnabled` | Sent as lowercase `true` or `false` when supplied |
| `isArchived` | `IsArchived` | Sent as lowercase `true` or `false` when supplied |
| `sortBy` | `SortBy` | Sort field |
| `pageIndex` | `PageIndex` | Zero-based page index |
| `pageSize` | `PageSize` | Requested page size |
| `fetchAll` | Not sent | Repeats requests from `pageIndex` until the remaining pages are collected |

For `fetchAll`, the default page index is `0` and the default page size is `100` when omitted. After the API response is collected, the `flag-list` release flag can shape the MCP result:

| `flag-list` variation | MCP result shape |
|---|---|
| `full` | Original FeatBit response |
| `short` | Array of flag keys |
| `key-ct-ut` | Array containing only `key`, `createdAt`, and `updatedAt` |

### `get_feature_flag`

```http
GET /api/v1/envs/{envId}/feature-flags/{key}
```

### `create_feature_flag`

Creates a disabled feature flag. Without `variationType` and `variations` it is a Boolean flag; `string`, `number` and `json` flags take their own `variations`. `enabledVariation` and `disabledVariation` accept a variation name or value and default to the first and the last variation.

```http
POST /api/v1/envs/{envId}/feature-flags
Content-Type: application/json
```

Example request body:

```json
{
  "envId": "<environment-id>",
  "name": "Checkout redesign",
  "key": "checkout-redesign",
  "isEnabled": false,
  "variationType": "boolean",
  "variations": [
    {
      "id": "<generated-true-variation-guid>",
      "value": "true",
      "name": "True"
    },
    {
      "id": "<generated-false-variation-guid>",
      "value": "false",
      "name": "False"
    }
  ],
  "enabledVariationId": "<generated-true-variation-guid>",
  "disabledVariationId": "<generated-false-variation-guid>",
  "description": "Optional description",
  "tags": ["checkout", "frontend"]
}
```

The server generates two distinct variation IDs. `description` and `tags` are omitted when their MCP arguments are blank. This request contract is covered for FeatBit versions 5.4.4 through 5.4.8.

### `toggle_feature_flag`

```http
PUT /api/v1/envs/{envId}/feature-flags/{key}/toggle/{status}
```

`status` is sent as lowercase `true` or `false`.

### `archive_feature_flag`

```http
PUT /api/v1/envs/{envId}/feature-flags/{key}/archive
```

### `update_feature_flag_rollout`

Accepts `rolloutAssignments` as a JSON array:

```json
[
  { "variationId": "variation-a", "percentage": 70 },
  { "variationId": "variation-b", "percentage": 30 }
]
```

The percentages must sum to `100`, within a tolerance of `0.01`. If they do not, the tool returns an error without calling the REST API. Valid percentages are converted to contiguous ranges and sent as a JSON Patch request:

```http
PATCH /api/v1/envs/{envId}/feature-flags/{key}
Content-Type: application/json
```

```json
[
  {
    "op": "replace",
    "path": "/fallthrough",
    "value": {
      "dispatchKey": "email",
      "includedInExpt": false,
      "variations": [
        {
          "id": "variation-a",
          "rollout": [0.0, 0.7],
          "exptRollout": 1.0
        },
        {
          "id": "variation-b",
          "rollout": [0.7, 1.0],
          "exptRollout": 1.0
        }
      ]
    }
  }
]
```

Only `/fallthrough` is replaced. Other feature flag settings are not included in the patch.

## Targeting tools

### `add_flag_target_users`

Reads the flag, moves the given users to the chosen variation and saves the complete targeting with the revision that was read:

```http
PUT /api/v1/envs/{envId}/feature-flags/{key}/targeting
Content-Type: application/json
```

`variation` accepts a variation ID, name or value. Other targeted users, rules and the default rollout are kept. The response contains a `note` when the flag is disabled and the change therefore has no effect yet.

## Audit-log tools

### `get_audit_logs`

```http
GET /api/v1/envs/{envId}/audit-logs
```

| MCP parameter | REST query parameter | Behavior |
|---|---|---|
| `query` | `Query` | Keyword or comment-fragment filter |
| `creatorId` | `CreatorId` | Creator ID filter |
| `refId` | `RefId` | Referenced resource ID filter |
| `refType` | `RefType` | Referenced resource type filter |
| `from` | `From` | Start timestamp in Unix milliseconds |
| `to` | `To` | End timestamp in Unix milliseconds |
| `crossEnvironment` | `CrossEnvironment=true` | Included only when the MCP value is `true` |
| `pageIndex` | `PageIndex` | Zero-based page index |
| `pageSize` | `PageSize` | Requested page size |
| `fetchAll` | Not sent | Repeats requests from `pageIndex` until the remaining pages are collected |

For `fetchAll`, the default page index is `0` and the default page size is `100` when omitted.

### `get_feature_flag_audit_logs`

The tool accepts either `flagId` or `flagKey`.

- When `flagId` is supplied, the tool queries audit logs directly.
- When only `flagKey` is supplied, it first resolves the feature flag ID:

```http
GET /api/v1/envs/{envId}/feature-flags/{flagKey}
```

It then calls:

```http
GET /api/v1/envs/{envId}/audit-logs?RefId={resolvedFlagId}&RefType=FeatureFlag
```

The other filters and pagination behavior are the same as `get_audit_logs`. If neither `flagId` nor `flagKey` is provided, the tool returns an error without calling the API.

## Evaluation tool

### `evaluate_feature_flags`

Evaluates feature flags for an end user through the evaluation service rather than the management API:

```http
POST {FeatBit:EventUri}/api/public/featureflag/evaluate
Authorization: <X-FeatBit-Env-Secret value>
Content-Type: application/json
```

Example request body:

```json
{
  "user": {
    "keyId": "user-1",
    "name": "Ada",
    "customizedProperties": [
      { "name": "country", "value": "US" },
      { "name": "age", "value": 30 }
    ]
  },
  "filter": {
    "keys": ["checkout", "search"],
    "tags": ["frontend", "mobile"],
    "tagFilterMode": "or"
  }
}
```

Request-building behavior:

- `userKeyId` is always sent as `user.keyId`.
- Blank `userName` is omitted.
- `customProperties` is parsed as a JSON array. Invalid JSON is ignored so evaluation can continue with the base user.
- `flagKeys` and `tags` are comma-separated MCP arguments that become JSON arrays.
- `filter` is omitted when both arrays are empty.
- `tagFilterMode` is included only when tags are present and defaults to `and` when omitted.

## Response and error behavior

- Successful FeatBit response bodies are returned unchanged unless a tool explicitly aggregates or shapes them.
- A non-success HTTP response with a body is returned unchanged so callers can see FeatBit validation and authorization details.
- A non-success HTTP response with an empty body becomes `{"error":"HTTP <status-code> <status-name>"}`.
- Exceptions caught inside `FeatBitApiClient`, such as transport failures, become `{"error":"<exception-message>"}`.
- Composite tools return an upstream JSON response unchanged when it does not contain the data needed for the next step.

## Implementation sources

- [Project tools](../FeatBit/FeatBit.McpServer/Tools/FeatBitApiTools.Projects.cs)
- [Environment tools](../FeatBit/FeatBit.McpServer/Tools/FeatBitApiTools.Environments.cs)
- [Feature flag and targeting tools](../FeatBit/FeatBit.McpServer/Tools/FeatBitApiTools.FeatureFlags.cs)
- [Audit-log tools](../FeatBit/FeatBit.McpServer/Tools/FeatBitApiTools.AuditLogs.cs)
- [Evaluation tool](../FeatBit/FeatBit.McpServer/Tools/FeatBitApiTools.Evaluation.cs)
- [REST client and header forwarding](../FeatBit/FeatBit.McpServer/Infrastructure/FeatBitApiClient.cs)
- [Route and payload contract tests](../tests/FeatBit.McpServer.Tests)

The provisioning request contracts were cross-checked against FeatBit's [Terraform Project client](https://github.com/featbit/terraform-provider-featbit/blob/18d1fa44594f5069761fec10be435bfc36677e9c/internal/client/projects.go) and [Terraform Environment client](https://github.com/featbit/terraform-provider-featbit/blob/18d1fa44594f5069761fec10be435bfc36677e9c/internal/client/environments.go).
