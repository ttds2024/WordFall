using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace WordFall.Server.Tests;

/// <summary>Negative and catalog-only regression coverage for VK Payments callbacks.
/// These cases intentionally stop before database access.</summary>
public sealed class VkPaymentsCallbackValidationTests : IClassFixture<VkPaymentsCallbackValidationTests.CallbackFactory>
{
    private const string Secret = "vk-payments-test-secret";
    private readonly CallbackFactory factory;

    public VkPaymentsCallbackValidationTests(CallbackFactory factory) => this.factory = factory;

    [Fact]
    public async Task RejectsInvalidSignature()
    {
        using var client = factory.CreateClient();
        var values = Notification(("sig", "00000000000000000000000000000000"));
        var response = await client.PostAsync("/payments/vk/callback", Form(values));
        await AssertError(response, 10);
    }

    [Fact]
    public async Task RejectsWrongAppIdEvenWhenSignatureIsValid()
    {
        using var client = factory.CreateClient();
        var values = Notification(("app_id", "99999999"));
        Sign(values);
        var response = await client.PostAsync("/payments/vk/callback", Form(values));
        await AssertError(response, 10);
    }

    [Fact]
    public async Task RejectsMissingUserIdentity()
    {
        using var client = factory.CreateClient();
        var values = Notification();
        values.Remove("user_id");
        Sign(values);
        var response = await client.PostAsync("/payments/vk/callback", Form(values));
        await AssertError(response, 10);
    }

    [Fact]
    public async Task RejectsNonFormEncodedBody()
    {
        using var client = factory.CreateClient();
        using var body = new StringContent("""{"notification_type":"get_item_test"}""", Encoding.UTF8, "application/json");
        var response = await client.PostAsync("/payments/vk/callback", body);
        await AssertError(response, 11);
    }

    [Fact]
    public async Task RejectsUnknownProduct()
    {
        using var client = factory.CreateClient();
        var values = Notification(("item", "unknown_gems"));
        Sign(values);
        var response = await client.PostAsync("/payments/vk/callback", Form(values));
        await AssertError(response, 20);
    }

    [Fact]
    public async Task RejectsRemoved1500GemProduct()
    {
        using var client = factory.CreateClient();
        var values = Notification(("item", "gems_1500"));
        Sign(values);
        var response = await client.PostAsync("/payments/vk/callback", Form(values));
        await AssertError(response, 20);
    }

    [Fact]
    public async Task RejectsUnsupportedNotificationType()
    {
        using var client = factory.CreateClient();
        var values = Notification(("notification_type", "subscription_status_change_test"));
        Sign(values);
        var response = await client.PostAsync("/payments/vk/callback", Form(values));
        await AssertError(response, 11);
    }

    [Fact]
    public async Task ReturnsConfiguredGemProductForValidGetItemTest()
    {
        using var client = factory.CreateClient();
        var values = Notification();
        Sign(values);
        var response = await client.PostAsync("/payments/vk/callback", Form(values));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var item = json.RootElement.GetProperty("response");
        Assert.Equal("gems_100", item.GetProperty("item_id").GetString());
        Assert.Equal("100 Gems", item.GetProperty("title").GetString());
        Assert.Equal(5, item.GetProperty("price").GetInt32());
        Assert.Equal(600, item.GetProperty("expiration").GetInt32());
    }

    private static Dictionary<string, string> Notification(params (string Key, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["app_id"] = "54953146",
            ["item"] = "gems_100",
            ["notification_type"] = "get_item_test",
            ["user_id"] = "200006033418"
        };
        foreach (var (key, value) in overrides) values[key] = value;
        return values;
    }

    private static void Sign(Dictionary<string, string> values)
    {
        var canonical = string.Concat(values.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => $"{pair.Key}={pair.Value}")) + Secret;
        values["sig"] = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    private static FormUrlEncodedContent Form(Dictionary<string, string> values) =>
        new(values.Select(pair => new KeyValuePair<string, string>(pair.Key, pair.Value)));

    private static async Task AssertError(HttpResponseMessage response, int expectedCode)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(expectedCode, json.RootElement.GetProperty("error").GetProperty("error_code").GetInt32());
        Assert.True(json.RootElement.GetProperty("error").GetProperty("critical").GetBoolean());
    }

    public sealed class CallbackFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["VK:PaymentsSecret"] = Secret,
                    ["VK:AppId"] = "54953146",
                    ["Economy:VkPayments:Gems100"] = "100",
                    ["Economy:VkPayments:Votes100"] = "5"
                }));
        }
    }
}
