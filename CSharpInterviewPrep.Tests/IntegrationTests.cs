#nullable enable
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace CSharpInterviewPrep.Tests;

internal sealed record ApiUserResponse(int Id, string Name);

public class IntegrationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public IntegrationTests(WebApplicationFactory<Program> factory)
    {
        // WebApplicationFactory boots the app in memory.
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Get_Root_RedirectsToIndexHtml()
    {
        // Arrange
        var client = new WebApplicationFactory<Program>().CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // Act
        var response = await client.GetAsync("/");

        // Assert
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/index.html", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Get_ApiUsers_ReturnsSuccessAndCorrectContentType()
    {
        // Act
        var response = await _client.GetAsync("/api/users");

        // Assert
        response.EnsureSuccessStatusCode(); // Status Code 200-299
        Assert.Equal("application/json; charset=utf-8", response.Content.Headers.ContentType?.ToString());

        // Optional: Assert on the content itself
        var users = await response.Content.ReadFromJsonAsync<List<ApiUserResponse>>();
        Assert.NotNull(users);
        Assert.Equal(3, users!.Count);
        Assert.Contains(users, u => string.Equals(u.Name, "Grace Hopper", StringComparison.OrdinalIgnoreCase));
    }
}
