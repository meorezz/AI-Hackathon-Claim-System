using System.Net;
using System.Net.Http.Json;
using Chubb.Application;
using Chubb.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.Kafka;
using Testcontainers.PostgreSql;
using Xunit;

namespace Chubb.IntegrationTests;

/// <summary>Tests run against throwaway Postgres + Kafka containers — never against Supabase.</summary>
public sealed class PolicyApiTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();
    private readonly KafkaContainer _kafka = new KafkaBuilder().WithImage("confluentinc/cp-kafka:7.6.1").Build();
    private WebApplicationFactory<Program> _factory = default!;

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_pg.StartAsync(), _kafka.StartAsync());
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Postgres", _pg.GetConnectionString());
            b.UseSetting("ConnectionStrings:Redis", "");
            b.UseSetting("Kafka:BootstrapServers", _kafka.GetBootstrapAddress());
        });
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _pg.DisposeAsync();
        await _kafka.DisposeAsync();
    }

    [Fact]
    public async Task Issue_then_get_policy_and_outbox_row_written()
    {
        var client = _factory.CreateClient();
        var res = await client.PostAsJsonAsync("/api/v1/policies",
            new IssuePolicyRequest("Tan Wei Ming", "TRAVEL", "MY", 120m, "MYR", new(2026, 12, 1), new(2027, 11, 30)));
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        var created = await res.Content.ReadFromJsonAsync<PolicyDto>();
        var fetched = await client.GetFromJsonAsync<PolicyDto>($"/api/v1/policies/{created!.Id}");
        fetched!.PolicyNumber.Should().Be(created.PolicyNumber);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Outbox.AnyAsync(o => o.Key == created.Id.ToString())).Should().BeTrue();
    }

    [Fact]
    public async Task Invalid_request_returns_400()
    {
        var res = await _factory.CreateClient().PostAsJsonAsync("/api/v1/policies",
            new IssuePolicyRequest("", "TRAVEL", "US", -1, "USD", new(2026, 12, 1), new(2026, 1, 1)));
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
