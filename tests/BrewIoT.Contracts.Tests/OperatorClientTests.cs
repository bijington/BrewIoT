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

    sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request);
    }
}
