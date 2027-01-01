using System.Net;
using System.Net.Http.Json;
using BrewIoT.Shared.Models.V1;
using Xunit;

namespace BrewIoT.Contracts.Tests;

public sealed class OperatorClientTests
{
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
