using System.Net;
using System.Text;
using RestSharp.Extensions;

namespace RestSharp.Tests.Integrated;

public sealed class DownloadResultTests : IDisposable {
    readonly WireMockServer _server = WireMockServer.Start();

    public DownloadResultTests() {
        var fileBytes = Encoding.UTF8.GetBytes("hello-stream-payload");

        _server
            .Given(Request.Create().WithPath("/file.bin"))
            .RespondWith(
                Response.Create()
                    .WithStatusCode(200)
                    .WithHeader("Content-Type", "application/octet-stream")
                    .WithHeader("Content-Disposition", "attachment; filename=\"report.bin\"")
                    .WithHeader("X-Custom-Header", "download-ok")
                    .WithBody(fileBytes)
            );

        _server
            .Given(Request.Create().WithPath("/error-json"))
            .RespondWith(
                Response.Create()
                    .WithStatusCode(404)
                    .WithHeader("Content-Type", "application/problem+json")
                    .WithHeader("X-Error-Trace", "trace-123")
                    .WithBody("{\"title\":\"Not Found\",\"status\":404}")
            );

        _server
            .Given(Request.Create().WithPath("/unavailable"))
            .RespondWith(
                Response.Create()
                    .WithStatusCode(503)
                    .WithHeader("Retry-After", "30")
                    .WithBody("temporarily unavailable")
            );
    }

    public void Dispose() => _server.Dispose();

    [Fact]
    public async Task DownloadAsync_success_returns_stream_and_metadata_without_buffering() {
        using var client = new RestClient(_server.Url!);
        IDownloadClient downloadClient = client;

        var request = new RestRequest("file.bin");
        var result  = await downloadClient.DownloadAsync(request);

        result.IsSuccess.Should().BeTrue();
        result.Stream.Should().NotBeNull();
        result.Response.StatusCode.Should().Be(HttpStatusCode.OK);
        result.Response.IsSuccessStatusCode.Should().BeTrue();
        result.Response.RawBytes.Should().BeNull();
        result.Response.Content.Should().BeNull();
        result.Response.ContentType.Should().Be("application/octet-stream");
        result.Response.GetContentHeaderValue("Content-Disposition").Should().Be("attachment; filename=\"report.bin\"");
        result.Response.GetHeaderValue("X-Custom-Header").Should().Be("download-ok");

#if NET
        await using var stream = result.Stream!;
#else
        using var stream = result.Stream!;
#endif
        var downloaded = await stream.ReadAsBytes(default);
        Encoding.UTF8.GetString(downloaded).Should().Be("hello-stream-payload");
    }

    [Fact]
    public async Task DownloadAsync_http_failure_returns_null_stream_and_full_response_even_with_ThrowOnAnyError() {
        using var client = new RestClient(new RestClientOptions(_server.Url!) { ThrowOnAnyError = true });

        var result = await client.DownloadAsync(new RestRequest("error-json"));

        result.IsSuccess.Should().BeFalse();
        result.Stream.Should().BeNull();
        result.Response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        result.Response.IsSuccessStatusCode.Should().BeFalse();
        result.Response.ContentType.Should().Be("application/problem+json");
        result.Response.GetHeaderValue("X-Error-Trace").Should().Be("trace-123");
        result.Response.Content.Should().Be("{\"title\":\"Not Found\",\"status\":404}");
        result.Response.ErrorException.Should().BeOfType<HttpRequestException>();
    }

    [Fact]
    public async Task DownloadAsync_service_unavailable_exposes_RetryAfter_header() {
        using var client = new RestClient(_server.Url!);

        var result = await client.DownloadAsync(new RestRequest("unavailable"));

        result.IsSuccess.Should().BeFalse();
        result.Stream.Should().BeNull();
        result.Response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        result.Response.GetHeaderValue("Retry-After").Should().Be("30");
        result.Response.Content.Should().Be("temporarily unavailable");
    }

    [Fact]
    public async Task DownloadAsync_transport_error_populates_error_response_without_throwing() {
        using var client = new RestClient(
            new RestClientOptions("https://dummy.org") {
                ConfigureMessageHandler = _ => new ThrowingMessageHandler(new HttpRequestException("Simulated transport failure")),
                ThrowOnAnyError         = true
            }
        );

        using var result = await client.DownloadAsync(new RestRequest("/"));

        result.IsSuccess.Should().BeFalse();
        result.Stream.Should().BeNull();
        result.Response.ResponseStatus.Should().Be(ResponseStatus.Error);
        result.Response.ErrorException.Should().BeOfType<HttpRequestException>();
        result.Response.ErrorMessage.Should().Contain("Simulated transport failure");
    }

    sealed class ThrowingMessageHandler(Exception exception) : HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromException<HttpResponseMessage>(exception);
    }

    [Fact]
    public async Task DownloadAsync_with_ResponseWriter_returning_null_marks_IsSuccess_false_and_preserves_response() {
        using var client = new RestClient(new RestClientOptions(_server.Url!) { ThrowOnAnyError = true });

        var copied  = new MemoryStream();
        var request = new RestRequest("file.bin") {
            ResponseWriter = responseStream => {
                responseStream.CopyTo(copied);
                return null;
            }
        };

        var result = await client.DownloadAsync(request);

        result.IsSuccess.Should().BeFalse();
        result.Stream.Should().BeNull();
        result.Response.IsSuccessStatusCode.Should().BeTrue();
        Encoding.UTF8.GetString(copied.ToArray()).Should().Be("hello-stream-payload");
    }
}
