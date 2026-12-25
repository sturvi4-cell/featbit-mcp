using System.Text.Json.Nodes;
using Xunit;

namespace FeatBit.McpServer.Tests;

public class ManagementToolTests
{
    private const string FlagJson = """
        {"success":true,"data":{
          "key":"checkout","name":"Checkout","description":"old","tags":["a"],"revision":"rev-1",
          "isEnabled":false,"isArchived":false,"variationType":"boolean","disabledVariationId":"v-off",
          "variations":[{"id":"v-on","name":"On","value":"true"},{"id":"v-off","name":"Off","value":"false"}],
          "targetUsers":[{"variationId":"v-off","keyIds":["ann","bob"]}],
          "rules":[],"exptIncludeAllTargets":true,
          "fallthrough":{"dispatchKey":null,"includedInExpt":false,"variations":[{"id":"v-off","rollout":[0,1],"exptRollout":1}]}}}
        """;

    private const string ProjectJson = """
        {"success":true,"data":{"id":"p1","key":"shop","environments":[{"id":"e1","key":"dev"}]}}
        """;

    private static JsonNode Body(RecordedRequest request) => JsonNode.Parse(request.Body!)!;

    [Fact]
    public async Task AddFlagTargetUsers_MovesUserAndKeepsOthers()
    {
        var handler = new RecordingHttpMessageHandler(FlagJson);
        var result = await ToolTestFactory.CreateTools(handler).AddFlagTargetUsers("e/1", "checkout", "ann", "true");

        Assert.Equal(HttpMethod.Put, handler.Requests[1].Method);
        Assert.Equal("/api/v1/envs/e%2F1/feature-flags/checkout/targeting", handler.Requests[1].Uri.PathAndQuery);
        var body = Body(handler.Requests[1]);
        Assert.Equal("rev-1", body["revision"]!.GetValue<string>());
        Assert.Equal(
            """[{"variationId":"v-off","keyIds":["bob"]},{"variationId":"v-on","keyIds":["ann"]}]""",
            body["targeting"]!["targetUsers"]!.ToJsonString());
        Assert.Equal("v-off", body["targeting"]!["disabledVariationId"]!.GetValue<string>());
        Assert.Single(body["targeting"]!["fallthrough"]!["variations"]!.AsArray());
        Assert.Contains("disabled", JsonNode.Parse(result)!["note"]!.GetValue<string>());
    }

    [Fact]
    public async Task RemoveFlagTargetUsers_DropsEmptyGroups()
    {
        var handler = new RecordingHttpMessageHandler(FlagJson);
        await ToolTestFactory.CreateTools(handler).RemoveFlagTargetUsers("e1", "checkout", "ann, bob");

        Assert.Empty(Body(handler.Requests[1])["targeting"]!["targetUsers"]!.AsArray());
    }

    [Fact]
    public async Task SetFeatureFlagRules_BuildsContinuousRolloutAndArrayValues()
    {
        var handler = new RecordingHttpMessageHandler(FlagJson);
        await ToolTestFactory.CreateTools(handler).SetFeatureFlagRules("e1", "checkout", """
            [{"conditions":[{"property":"keyId","op":"IsOneOf","value":["a","b"]}],
              "rollout":[{"variation":"On","percentage":33.33},{"variation":"Off","percentage":66.67}]}]
            """);

        var rule = Body(handler.Requests[1])["targeting"]!["rules"]![0]!;
        Assert.Equal("""["a","b"]""", rule["conditions"]![0]!["value"]!.GetValue<string>());
        Assert.Equal("[0,0.3333]", rule["variations"]![0]!["rollout"]!.ToJsonString());
        Assert.Equal("[0.3333,1]", rule["variations"]![1]!["rollout"]!.ToJsonString());
    }

    [Theory]
    [InlineData("""[{"conditions":[],"variation":"On"}]""")]
    [InlineData("""[{"conditions":[{"property":"x","op":"Nope","value":"1"}],"variation":"On"}]""")]
    [InlineData("""[{"conditions":[{"property":"x","op":"Equal","value":"1"}],"variation":"Missing"}]""")]
    [InlineData("""[{"conditions":[{"property":"x","op":"Equal","value":"1"}],"rollout":[{"variation":"On","percentage":50}]}]""")]
    [InlineData("not json")]
    public async Task SetFeatureFlagRules_InvalidInput_ChangesNothing(string rules)
    {
        var handler = new RecordingHttpMessageHandler(FlagJson);
        var result = await ToolTestFactory.CreateTools(handler).SetFeatureFlagRules("e1", "checkout", rules);

        Assert.NotNull(JsonNode.Parse(result)!["error"]);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task UpdateFeatureFlagInfo_KeepsOmittedFields()
    {
        var handler = new RecordingHttpMessageHandler(FlagJson);
        await ToolTestFactory.CreateTools(handler).UpdateFeatureFlagInfo("e1", "checkout", name: "New");

        Assert.Equal(
            """{"name":"New","description":"old","tags":["a"]}""",
            Body(handler.Requests[1]).ToJsonString());
    }

    [Fact]
    public async Task UpdateFeatureFlagVariations_RefusesToRemoveServedVariation()
    {
        var handler = new RecordingHttpMessageHandler(FlagJson);
        var result = await ToolTestFactory.CreateTools(handler)
            .UpdateFeatureFlagVariations("e1", "checkout", """[{"id":"v-on","name":"On","value":"true"}]""");

        Assert.Contains("Off", JsonNode.Parse(result)!["error"]!.GetValue<string>());
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task CreateFeatureFlag_WithCustomValues_UsesThem()
    {
        var handler = new RecordingHttpMessageHandler();
        await ToolTestFactory.CreateTools(handler).CreateFeatureFlag(
            "e1", "Color", "color", variationType: "string",
            variations: """[{"name":"Blue","value":"blue"},{"name":"Green","value":"green"},{"value":"red"}]""",
            enabledVariation: "green", disabledVariation: "Blue");

        var body = Body(Assert.Single(handler.Requests));
        Assert.Equal("string", body["variationType"]!.GetValue<string>());
        Assert.Equal("red", body["variations"]![2]!["name"]!.GetValue<string>());
        Assert.Equal(body["variations"]![1]!["id"]!.GetValue<string>(), body["enabledVariationId"]!.GetValue<string>());
        Assert.Equal(body["variations"]![0]!["id"]!.GetValue<string>(), body["disabledVariationId"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("string", null)]
    [InlineData("number", """[{"value":"abc"}]""")]
    [InlineData("colour", """[{"value":"abc"}]""")]
    public async Task CreateFeatureFlag_InvalidValues_SendsNothing(string type, string? variations)
    {
        var handler = new RecordingHttpMessageHandler();
        var result = await ToolTestFactory.CreateTools(handler)
            .CreateFeatureFlag("e1", "X", "x", variationType: type, variations: variations);

        Assert.NotNull(JsonNode.Parse(result)!["error"]);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("wrong")]
    [InlineData("checkout")]
    public async Task DeleteFeatureFlag_WrongKeyOrNotArchived_DeletesNothing(string confirmKey)
    {
        var handler = new RecordingHttpMessageHandler(FlagJson);
        var result = await ToolTestFactory.CreateTools(handler).DeleteFeatureFlag("e1", "checkout", confirmKey);

        Assert.Contains("Nothing was deleted", result);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task DeleteFeatureFlag_ArchivedAndConfirmed_Deletes()
    {
        var handler = new RecordingHttpMessageHandler(FlagJson.Replace("\"isArchived\":false", "\"isArchived\":true"));
        await ToolTestFactory.CreateTools(handler).DeleteFeatureFlag("e1", "checkout", "checkout");

        Assert.Equal(HttpMethod.Delete, handler.Requests[1].Method);
    }

    [Theory]
    [InlineData("e1", "DEV", 1)]
    [InlineData("other", "dev", 1)]
    [InlineData("e1", "dev", 2)]
    public async Task DeleteEnvironment_RequiresExactKeyOfThatEnvironment(string envId, string confirmKey, int requests)
    {
        var handler = new RecordingHttpMessageHandler(ProjectJson);
        await ToolTestFactory.CreateTools(handler).DeleteEnvironment("p1", envId, confirmKey);

        Assert.Equal(requests, handler.Requests.Count);
        if (requests == 2)
        {
            Assert.Equal(HttpMethod.Delete, handler.Requests[1].Method);
            Assert.Equal("/api/v1/projects/p1/envs/e1", handler.Requests[1].Uri.PathAndQuery);
        }
    }

    [Theory]
    [InlineData("dev", 1)]
    [InlineData("shop", 2)]
    public async Task DeleteProject_RequiresExactKey(string confirmKey, int requests)
    {
        var handler = new RecordingHttpMessageHandler(ProjectJson);
        await ToolTestFactory.CreateTools(handler).DeleteProject("p1", confirmKey);

        Assert.Equal(requests, handler.Requests.Count);
    }

    [Fact]
    public async Task DeleteSegment_UsedByFlag_DeletesNothing()
    {
        var handler = new RecordingHttpMessageHandler(
            """{"success":true,"data":{"key":"staff","isArchived":true}}""",
            """{"success":true,"data":[{"key":"checkout"}]}""");
        var result = await ToolTestFactory.CreateTools(handler).DeleteSegment("e1", "s1", "staff");

        Assert.Contains("checkout", result);
        Assert.DoesNotContain(handler.Requests, request => request.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task UpdateSegmentUsers_MovesUserBetweenLists()
    {
        var handler = new RecordingHttpMessageHandler(
            """{"success":true,"data":{"included":["ann"],"excluded":["bob"],"rules":[{"id":"r"}]}}""");
        await ToolTestFactory.CreateTools(handler).UpdateSegmentUsers("e1", "s1", "bob", "include");

        Assert.Equal(
            """{"included":["ann","bob"],"excluded":[],"rules":[{"id":"r"}]}""",
            Body(handler.Requests[1]).ToJsonString());
    }

    [Fact]
    public async Task CreateSegment_ReadsOrganizationKeyFromExistingSegment()
    {
        var handler = new RecordingHttpMessageHandler(
            ProjectJson,
            """{"success":true,"data":{"items":[{"scopes":["organization/acme:project/shop:env/dev"]}]}}""");
        await ToolTestFactory.CreateTools(handler).CreateSegment("p1", "e1", "Staff", "staff");

        Assert.Equal(
            "organization/acme:project/shop:env/dev",
            Body(handler.Requests[2])["scopes"]![0]!.GetValue<string>());
    }

    [Fact]
    public async Task ApiError_IsReturnedUnchanged()
    {
        const string error = """{"success":false,"errors":["ResourceNotFound"],"data":null}""";
        var handler = new RecordingHttpMessageHandler(error);
        var result = await ToolTestFactory.CreateTools(handler).AddFlagTargetUsers("e1", "nope", "ann", "true");

        Assert.Equal(error, result);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task EvaluateFeatureFlags_WithEnvironment_UsesItsServerKey()
    {
        var handler = new RecordingHttpMessageHandler(
            """{"success":true,"data":{"secrets":[{"type":"client","value":"c"},{"type":"server","value":"s"}]}}""");
        await ToolTestFactory.CreateTools(handler).EvaluateFeatureFlags("ann", projectId: "p1", envId: "e1");

        Assert.Equal("/api/v1/projects/p1/envs/e1", handler.Requests[0].Uri.PathAndQuery);
        Assert.Equal("s", Assert.Single(handler.Requests[1].Headers["Authorization"]));
    }

    [Theory]
    [InlineData("members", null, null, "/api/v1/members?PageIndex=0&PageSize=50&SearchText=a%26b")]
    [InlineData("experiments", "e1", null, "/api/v1/envs/e1/experiments?PageIndex=0&PageSize=50&Name=a%26b")]
    [InlineData("policies", null, "x/1", "/api/v1/policies/x%2F1")]
    [InlineData("audit-logs", null, "o1", "/api/v1/audit-logs?PageIndex=0&PageSize=50&Query=a%26b&Scope=Organization&ScopeId=o1")]
    [InlineData("audit-logs", null, null, null)]
    [InlineData("experiments", null, null, null)]
    [InlineData("access-tokens", null, null, null)]
    [InlineData("../workspaces", null, null, null)]
    public async Task GetResources_AllowsOnlyListedResources(string resource, string? envId, string? id, string? expected)
    {
        var handler = new RecordingHttpMessageHandler("{}");
        await ToolTestFactory.CreateTools(handler).GetResources(resource, envId, id, "a&b");

        Assert.Equal(expected, handler.Requests.SingleOrDefault()?.Uri.PathAndQuery);
    }
}
