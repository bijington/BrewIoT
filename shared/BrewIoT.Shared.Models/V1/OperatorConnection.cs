using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace BrewIoT.Shared.Models.V1;

public sealed record LiveStatus(DeviceSnapshot? Snapshot, string Message, bool Reconnecting = false)
{
    public static LiveStatus From(DeviceSnapshot snapshot)
    {
        var state = !snapshot.Online ? "Offline" : snapshot.Report == null ? "Stale"
            : snapshot.Report.StagePhase ?? snapshot.Report.Status;
        var pending = snapshot.RequestedState switch
        {
            "DispatchPending" => "Start pending",
            "DispatchUncertain" => "Start unconfirmed",
            "CancelPending" => "Cancellation unconfirmed",
            "PausePending" => "Pause pending",
            "ResumePending" => "Resume pending",
            _ => null
        };
        return new(snapshot, pending == null ? state : $"{state} · {pending}");
    }
}

public sealed class OperatorConnection : IDisposable
{
    readonly HttpClient http;
    readonly string token;
    public Uri Address { get; }
    public OperatorClient Client { get; }

    public OperatorConnection(string address, string token)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0 || uri.PathAndQuery != "/" || uri.Fragment.Length != 0)
            throw new ArgumentException("Enter an HTTPS server address without a path or credentials.");
        if (token.Length is < 32 or > 1024 || !token.All(c => c is >= '!' and <= '~'))
            throw new ArgumentException("Enter a valid access token.");
        Address = uri;
        this.token = token;
        http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            { Timeout = TimeSpan.FromSeconds(15) };
        Configure(http);
        Client = new(http);
    }

    public void Configure(HttpClient client)
    {
        client.BaseAddress = Address;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
    }

    public static string Describe(Exception error) => error switch
    {
        HttpRequestException { StatusCode: HttpStatusCode.Unauthorized } => "Sign in again. The token was rejected.",
        HttpRequestException { StatusCode: HttpStatusCode.Forbidden } => "Operator permission required.",
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "This item is no longer available.",
        HttpRequestException { StatusCode: HttpStatusCode.Conflict } => "The request conflicts with current state. Refresh and try again.",
        HttpRequestException { StatusCode: HttpStatusCode.UnprocessableEntity or HttpStatusCode.BadRequest } => "Check the supplied values.",
        HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => "Cannot verify the server certificate.",
        ArgumentException => "Check the HTTPS address and access token.",
        JsonException => "The server returned an incompatible response.",
        OperationCanceledException => "The connection timed out.",
        _ => "Cannot connect to the server."
    };

    // Pin negotiation, polling and sends to the validated origin, including SignalR redirects.
    sealed class OriginHandler(Uri origin, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri?.GetLeftPart(UriPartial.Authority) != origin.GetLeftPart(UriPartial.Authority))
                throw new HttpRequestException("Unexpected hub address.", null, HttpStatusCode.Forbidden);
            return base.SendAsync(request, ct);
        }
    }

    HubConnection Hub() => new HubConnectionBuilder().WithUrl(new Uri(Address, Monitoring.HubPath), options =>
    {
        options.Transports = HttpTransportType.LongPolling;
        options.AccessTokenProvider = () => Task.FromResult<string?>(token);
        options.HttpMessageHandlerFactory = handler =>
        {
            if (handler is HttpClientHandler client) client.AllowAutoRedirect = false;
            return new OriginHandler(Address, handler);
        };
    }).AddJsonProtocol(o => o.PayloadSerializerOptions.TypeInfoResolverChain.Insert(0, OperatorJson.Default)).Build();

    // A new subscription always begins with an authoritative snapshot. Never replay writes.
    public async IAsyncEnumerable<LiveStatus> WatchAsync(Guid id, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var failures = 0;
        while (!ct.IsCancellationRequested)
        {
            Exception? failure = null;
            var receivedSnapshot = false;
            await using (var stream = Subscribe(id, ct).GetAsyncEnumerator(ct))
            {
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        if (!await stream.MoveNextAsync()) break;
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested &&
                        ex is HttpRequestException or IOException or OperationCanceledException or
                            Microsoft.AspNetCore.SignalR.HubException or JsonException or InvalidOperationException)
                    {
                        failure = ex;
                        break;
                    }
                    if (receivedSnapshot) failures = 0;
                    receivedSnapshot = true;
                    yield return LiveStatus.From(stream.Current);
                }
            }
            if (ct.IsCancellationRequested) yield break;
            if (failure is HttpRequestException { StatusCode: >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError }
                or HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } or JsonException)
            {
                yield return new(null, Describe(failure));
                yield break;
            }
            yield return new(null, "Stale · Reconnecting", true);
            await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, 1 << Math.Min(5, failures++))), ct);
        }
    }

    async IAsyncEnumerable<DeviceSnapshot> Subscribe(Guid id, [EnumeratorCancellation] CancellationToken ct)
    {
        yield return await Client.SnapshotAsync(id, ct);
        await using var hub = Hub();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        await hub.StartAsync(deadline.Token);
        await foreach (var snapshot in hub.StreamAsync<DeviceSnapshot>(Monitoring.Stream, id, deadline.Token))
        {
            if (snapshot.DeviceId != id) throw new JsonException();
            deadline.CancelAfter(TimeSpan.FromSeconds(20));
            yield return snapshot;
        }
    }

    public void Dispose() => http.Dispose();
}
