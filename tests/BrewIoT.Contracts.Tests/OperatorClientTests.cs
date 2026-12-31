using System.Net;
using System.Net.Http.Json;
using BrewIoT.Shared.Models.V1;
using Xunit;

namespace BrewIoT.Contracts.Tests;

public sealed class OperatorClientTests
{
    [Theory]
    [InlineData("http://brew.local")]
    [InlineData("https://secret@brew.local")]
    [InlineData("https://brew.local/?access_token=unsafe")]
    [InlineData("https://brew.local/other")]
    [InlineData("https://brew.local/#fragment")]
    public void RejectsUnsafeServerAddresses(string address) =>
        Assert.Throws<ArgumentException>(() => new OperatorConnection(address, new string('a', 32)));

    [Fact]
    public void ConnectionUsesItsOwnOriginAndCredential()
    {
        using var session = new OperatorConnection("https://brew.local:7207", new string('a', 32));
        using var http = new HttpClient();
        session.Configure(http);
        Assert.Equal("https://brew.local:7207/", http.BaseAddress!.AbsoluteUri);
        Assert.Equal("Bearer", http.DefaultRequestHeaders.Authorization!.Scheme);
        Assert.Equal(new string('a', 32), http.DefaultRequestHeaders.Authorization.Parameter);
        Assert.Throws<ArgumentException>(() => new OperatorConnection("https://brew.local", new string('a', 32) + "\r\n"));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "Sign in")]
    [InlineData(HttpStatusCode.Forbidden, "Operator permission")]
    [InlineData(HttpStatusCode.Conflict, "conflicts")]
    [InlineData(HttpStatusCode.UnprocessableEntity, "values")]
    public void ClientErrorsDoNotExposeServerDetails(HttpStatusCode code, string message)
    {
        var result = OperatorConnection.Describe(new HttpRequestException("private", null, code));
        Assert.Contains(message, result);
        Assert.DoesNotContain("private", result);
    }

    [Fact]
    public void BothClientsDistinguishStaleFromUnconfirmedControl()
    {
        var offline = new DeviceSnapshot(Guid.NewGuid(), false, null, Guid.NewGuid(), "CancelPending", null, null);
        Assert.Equal("Offline · Cancellation unconfirmed", LiveStatus.From(offline).Message);
        var stale = offline with { Online = true, RequestedState = "DispatchUncertain" };
        Assert.Equal("Stale · Start unconfirmed", LiveStatus.From(stale).Message);
        var current = stale with { RequestedState = "Running",
            Report = new(Guid.NewGuid(), 2, DateTimeOffset.UnixEpoch, "running", stale.ActiveJobId, null, 0, 0, 1, "holding") };
        Assert.Equal("holding", LiveStatus.From(current).Message);
    }

    [Fact]
    public async Task SharedClientUsesVersionedPathsAndOnlySendsEditedFields()
    {
        var token = Guid.NewGuid();
        var id = Guid.NewGuid();
        using var http = new HttpClient(new Handler(async request =>
        {
            Assert.Equal(HttpMethod.Put, request.Method);
            Assert.Equal($"/api/v1/versions/{id}/metadata", request.RequestUri!.AbsolutePath);
            var edit = await request.Content!.ReadFromJsonAsync(OperatorJson.Default.MetadataEdit);
            Assert.Equal(new MetadataEdit(token, "Amber", null, "Test"), edit);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new RevisionRequest(id), OperatorJson.Default.RevisionRequest)
            };
        })) { BaseAddress = new Uri("https://example.invalid") };
        var result = await new OperatorClient(http).EditMetadataAsync(id, new(token, "Amber", null, "Test"));
        Assert.Equal(id, result.ConcurrencyToken);
    }

    [Fact]
    public async Task SharedClientPreservesConflictStatus()
    {
        using var http = new HttpClient(new Handler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict))))
            { BaseAddress = new Uri("https://example.invalid") };
        var exception = await Assert.ThrowsAsync<HttpRequestException>(() =>
            new OperatorClient(http).PublishAsync(Guid.NewGuid(), new(Guid.NewGuid())));
        Assert.Equal(HttpStatusCode.Conflict, exception.StatusCode);
    }

    [Fact]
    public async Task MonitoringUsesUtcAndSharedBucketContract()
    {
        var id = Guid.NewGuid();
        var from = DateTimeOffset.UnixEpoch.ToOffset(TimeSpan.FromHours(1));
        var bucket = new ReadingBucket(from.ToUniversalTime(), 2, 1, 19, 19, 19, null, false);
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Equal($"/api/v1/devices/{id}/buckets?from=1970-01-01T00:00:00.0000000Z&to=1970-01-01T01:00:00.0000000Z&minutes=5",
                request.RequestUri!.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new[] { bucket }, OperatorJson.Default.ReadingBucketArray)
            });
        })) { BaseAddress = new Uri("https://example.invalid") };
        Assert.Equal(bucket, Assert.Single(await new OperatorClient(http).BucketsAsync(id, from, from.AddHours(1), 5)));
    }

    sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request);
    }
}
