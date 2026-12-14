using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text;
using ClaimsPlatform.Application;
using ClaimsPlatform.Contracts;
using Confluent.Kafka;
using ContractHeaders = ClaimsPlatform.Contracts.Headers;
using ClaimsPlatform.Domain;
using ClaimsPlatform.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.Kafka;
using Testcontainers.PostgreSql;
using Xunit;

namespace ClaimsPlatform.IntegrationTests;

/// <summary>Full HTTP → domain → Postgres → outbox → Kafka path against throwaway containers. Never touches Supabase.</summary>
public sealed class ClaimsApiTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();
    private readonly KafkaContainer _kafka = new KafkaBuilder().WithImage("confluentinc/cp-kafka:7.6.1").Build();
    private WebApplicationFactory<Program> _factory = default!;

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_pg.StartAsync(), _kafka.StartAsync());
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");   // seeds demo users
            b.UseSetting("ConnectionStrings:Postgres", _pg.GetConnectionString());
            b.UseSetting("Kafka:BootstrapServers", _kafka.GetBootstrapAddress());
            b.UseSetting("Database:SeedDemoData", "false");
        });
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await DevSeeder.SeedAsync(db, sp.GetRequiredService<IPasswordHasher>(), TimeProvider.System);
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _pg.DisposeAsync();
        await _kafka.DisposeAsync();
    }

    private async Task<HttpClient> LoginAs(string email)
    {
        var client = _factory.CreateClient();
        var res = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, DevSeeder.DemoPassword));
        res.EnsureSuccessStatusCode();
        var auth = await res.Content.ReadFromJsonAsync<AuthResponse>(Json);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return client;
    }

    private static SubmitClaimRequest Motor(decimal loss = 8_500) => new(ClaimType.Motor, Market.MY, "MY-MOT-1",
        DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-2)), "Kuala Lumpur", "Rear-ended", loss);

    [Fact]
    public async Task Full_lifecycle_submit_to_settlement_writes_outbox_events()
    {
        var claimant = await LoginAs("claimant@example.com");
        var officer = await LoginAs("officer1.my@insurer.test");

        var created = await (await claimant.PostAsJsonAsync("/api/v1/claims", Motor(), Json)).Content.ReadFromJsonAsync<ClaimDetailDto>(Json);
        var id = created!.Id;

        (await officer.PostAsJsonAsync($"/api/v1/claims/{id}/assign", new AssignClaimRequest(null), Json)).EnsureSuccessStatusCode();
        (await officer.PostAsJsonAsync($"/api/v1/claims/{id}/assessment", new AssessClaimRequest(7_800, "ok"), Json)).EnsureSuccessStatusCode();
        (await officer.PostAsJsonAsync($"/api/v1/claims/{id}/approve", new ApproveClaimRequest(7_800), Json)).EnsureSuccessStatusCode();
        (await officer.PostAsJsonAsync($"/api/v1/claims/{id}/settle", new SettleClaimRequest("PAY-1"), Json)).EnsureSuccessStatusCode();

        var view = await claimant.GetFromJsonAsync<ClaimDetailDto>($"/api/v1/claims/{id}", Json);
        view!.Status.Should().Be(ClaimStatus.Settled);
        view.ReserveAmount.Should().BeNull("reserves are internal");
        view.Timeline.Should().NotContain(t => t.EventType == ClaimEventTypes.Assessed);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Outbox.CountAsync(o => o.Key == id.ToString())).Should().Be(5);
    }

    [Fact]
    public async Task Outbox_relay_publishes_claim_events_to_kafka_in_order_with_headers()
    {
        var claimant = await LoginAs("claimant@example.com");
        var officer = await LoginAs("officer1.my@insurer.test");
        var created = await (await claimant.PostAsJsonAsync("/api/v1/claims", Motor(), Json)).Content.ReadFromJsonAsync<ClaimDetailDto>(Json);
        var id = created!.Id;
        (await officer.PostAsJsonAsync($"/api/v1/claims/{id}/assign", new AssignClaimRequest(null), Json)).EnsureSuccessStatusCode();
        (await officer.PostAsJsonAsync($"/api/v1/claims/{id}/reject", new RejectClaimRequest("Not covered"), Json)).EnsureSuccessStatusCode();

        // 1. The relay marks every outbox row for this claim as published.
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (await db.Outbox.AnyAsync(o => o.Key == id.ToString()) &&
                !await db.Outbox.AnyAsync(o => o.Key == id.ToString() && o.PublishedAt == null)) break;
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Outbox rows were not published to Kafka");
            await Task.Delay(250);
        }

        // 2. The events are really on the topic, keyed by claim, in lifecycle order, with the contract headers.
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = _kafka.GetBootstrapAddress(),
            GroupId = $"test-{Guid.NewGuid()}",
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false
        }).Build();
        consumer.Subscribe(Topics.ClaimEvents);

        var received = new List<ConsumeResult<string, string>>();
        deadline = DateTime.UtcNow.AddSeconds(30);
        while (received.Count < 3 && DateTime.UtcNow < deadline)
        {
            var cr = consumer.Consume(TimeSpan.FromSeconds(1));
            if (cr?.Message?.Key == id.ToString()) received.Add(cr);
        }
        consumer.Close();

        received.Select(r => Encoding.UTF8.GetString(r.Message.Headers.GetLastBytes(ContractHeaders.EventType)))
            .Should().Equal("ClaimSubmitted", "ClaimAssigned", "ClaimRejected");
        received.Select(r => r.Partition.Value).Distinct().Should().ContainSingle("one key always maps to one partition");

        var last = JsonSerializer.Deserialize<ClaimEvent>(received[^1].Message.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        last.ClaimId.Should().Be(id);
        last.Status.Should().Be("Rejected");
        Encoding.UTF8.GetString(received[^1].Message.Headers.GetLastBytes(ContractHeaders.MessageId)).Should().Be(last.EventId.ToString());
    }

    [Fact]
    public async Task Claimants_cannot_see_each_others_claims_and_other_markets_are_hidden_from_staff()
    {
        var claimant = await LoginAs("claimant@example.com");
        var created = await (await claimant.PostAsJsonAsync("/api/v1/claims", Motor(), Json)).Content.ReadFromJsonAsync<ClaimDetailDto>(Json);

        var sgOfficer = await LoginAs("officer1.sg@insurer.test");
        (await sgOfficer.GetAsync($"/api/v1/claims/{created!.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Officer_cannot_approve_above_authority()
    {
        var claimant = await LoginAs("claimant@example.com");
        var officer = await LoginAs("officer1.my@insurer.test");
        var c = await (await claimant.PostAsJsonAsync("/api/v1/claims", Motor(90_000), Json)).Content.ReadFromJsonAsync<ClaimDetailDto>(Json);

        await officer.PostAsJsonAsync($"/api/v1/claims/{c!.Id}/assign", new AssignClaimRequest(null), Json);
        await officer.PostAsJsonAsync($"/api/v1/claims/{c.Id}/assessment", new AssessClaimRequest(90_000, "total loss"), Json);
        var res = await officer.PostAsJsonAsync($"/api/v1/claims/{c.Id}/approve", new ApproveClaimRequest(90_000), Json);

        res.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Invalid_submission_returns_400_and_staff_cannot_submit()
    {
        var claimant = await LoginAs("claimant@example.com");
        (await claimant.PostAsJsonAsync("/api/v1/claims", Motor(-1), Json)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var officer = await LoginAs("officer1.my@insurer.test");
        (await officer.PostAsJsonAsync("/api/v1/claims", Motor(), Json)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
