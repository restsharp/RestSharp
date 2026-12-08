#nullable enable
using System.Net;
using System.Text;
using RestSharp.Extensions;
using RestSharp.Interceptors;

namespace RestSharp.Tests;

public class DownloadResultEdgeCaseTests {
    [Fact]
    public async Task DownloadAsync_completes_before_gated_body_arrives_proving_non_buffering_streaming() {
        var gate        = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var payload     = Encoding.UTF8.GetBytes("streamed-after-headers");
        var bodyContent = new NonSeekableStreamContent(new GatedReadStream(payload, gate.Task));

        using var client = new RestClient(
            new RestClientOptions("https://dummy.org") {
                ConfigureMessageHandler = _ => new StaticResponseHandler(() => {
                    var message = new HttpResponseMessage(HttpStatusCode.OK) { Content = bodyContent };
                    message.Headers.TryAddWithoutValidation("X-Stream-Ready", "yes");
                    return message;
                })
            }
        );

        try {
            var downloadTask = client.DownloadAsync(new RestRequest("file.bin"));
            var completed    = await Task.WhenAny(downloadTask, Task.Delay(TimeSpan.FromSeconds(5)));
            completed.Should().Be(downloadTask);

            using var result = await downloadTask;
            result.IsSuccess.Should().BeTrue();
            result.Response.GetHeaderValue("X-Stream-Ready").Should().Be("yes");
            result.Response.RawBytes.Should().BeNull();
            result.Response.Content.Should().BeNull();

            gate.SetResult(true);

            var readBytes = await result.Stream!.ReadAsBytes(default);
            Encoding.UTF8.GetString(readBytes).Should().Be("streamed-after-headers");
        }
        finally {
            gate.TrySetResult(true);
        }
    }

    [Fact]
    public async Task DownloadAsync_bounds_oversized_error_body_without_content_length_and_marks_truncated() {
        var oversizedLength = RestClient.MaxDownloadErrorBodyBytes + 512;
        var stream          = new TrackingRepeatingStream((byte)'e', oversizedLength);

        using var client = new RestClient(
            new RestClientOptions("https://dummy.org") {
                ConfigureMessageHandler = _ => new StaticResponseHandler(() => {
                    var message = new HttpResponseMessage(HttpStatusCode.InternalServerError) {
                        Content = new NonSeekableStreamContent(stream)
                    };
                    message.Headers.TryAddWithoutValidation("X-Error-Id", "err-large");
                    return message;
                })
            }
        );

        using var result = await client.DownloadAsync(new RestRequest("oversized-error"));

        result.IsSuccess.Should().BeFalse();
        result.Stream.Should().BeNull();
        result.IsErrorBodyTruncated.Should().BeTrue();
        result.Response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        result.Response.GetHeaderValue("X-Error-Id").Should().Be("err-large");
        result.Response.RawBytes!.Length.Should().Be(RestClient.MaxDownloadErrorBodyBytes);
        result.Response.Content!.Length.Should().Be(RestClient.MaxDownloadErrorBodyBytes);
        stream.BytesRead.Should().BeLessThanOrEqualTo(RestClient.MaxDownloadErrorBodyBytes + 1);
    }

    [Fact]
    public async Task DownloadAsync_exact_error_body_limit_is_not_marked_truncated() {
        var stream = new TrackingRepeatingStream((byte)'x', RestClient.MaxDownloadErrorBodyBytes);

        using var client = new RestClient(
            new RestClientOptions("https://dummy.org") {
                ConfigureMessageHandler = _ => new StaticResponseHandler(() => new HttpResponseMessage(HttpStatusCode.BadRequest) {
                    Content = new NonSeekableStreamContent(stream)
                })
            }
        );

        using var result = await client.DownloadAsync(new RestRequest("exact-limit-error"));

        result.IsSuccess.Should().BeFalse();
        result.IsErrorBodyTruncated.Should().BeFalse();
        result.Response.RawBytes!.Length.Should().Be(RestClient.MaxDownloadErrorBodyBytes);
    }

    [Fact]
    public async Task DownloadAsync_enforces_request_timeout_when_error_body_stalls_after_headers() {
        using var client = new RestClient(
            new RestClientOptions("https://dummy.org") {
                ConfigureMessageHandler = _ => new StaticResponseHandler(() => {
                    var message = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) {
                        Content = new NonSeekableStreamContent(new BlockingReadStream())
                    };
                    message.Headers.TryAddWithoutValidation("Retry-After", "60");
                    return message;
                })
            }
        );

        var request = new RestRequest("stalling-error") { Timeout = TimeSpan.FromMilliseconds(150) };

        var downloadTask = client.DownloadAsync(request);
        var completed    = await Task.WhenAny(downloadTask, Task.Delay(TimeSpan.FromSeconds(5)));
        completed.Should().Be(downloadTask);

        using var result = await downloadTask;
        result.IsSuccess.Should().BeFalse();
        result.Stream.Should().BeNull();
        result.Response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        result.Response.GetHeaderValue("Retry-After").Should().Be("60");
        result.Response.ResponseStatus.Should().Be(ResponseStatus.TimedOut);
        result.Response.ErrorException.Should().BeAssignableTo<OperationCanceledException>();
    }

    [Fact]
    public async Task DownloadAsync_distinguishes_caller_cancellation_while_reading_error_body() {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        using var client = new RestClient(
            new RestClientOptions("https://dummy.org") {
                ConfigureMessageHandler = _ => new StaticResponseHandler(() => new HttpResponseMessage(HttpStatusCode.BadGateway) {
                    Content = new NonSeekableStreamContent(new BlockingReadStream())
                })
            }
        );

        var request = new RestRequest("cancel-error") { Timeout = TimeSpan.FromSeconds(10) };
        using var result = await client.DownloadAsync(request, cts.Token);

        result.IsSuccess.Should().BeFalse();
        result.Response.StatusCode.Should().Be(HttpStatusCode.BadGateway);
        result.Response.ResponseStatus.Should().Be(ResponseStatus.Aborted);
        result.Response.ErrorException.Should().BeAssignableTo<OperationCanceledException>();
    }

    [Fact]
    public async Task DownloadAsync_preserves_headers_and_status_when_error_body_read_throws_io_exception() {
        using var client = new RestClient(
            new RestClientOptions("https://dummy.org") {
                ThrowOnAnyError         = true,
                ConfigureMessageHandler = _ => new StaticResponseHandler(() => {
                    var message = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) {
                        Content = new NonSeekableStreamContent(new FaultingStream(new IOException("Connection reset during body read")))
                    };
                    message.Headers.TryAddWithoutValidation("Retry-After", "45");
                    return message;
                })
            }
        );

        using var result = await client.DownloadAsync(new RestRequest("io-fail"));

        result.IsSuccess.Should().BeFalse();
        result.Stream.Should().BeNull();
        result.Response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        result.Response.GetHeaderValue("Retry-After").Should().Be("45");
        result.Response.ResponseStatus.Should().Be(ResponseStatus.Error);
        result.Response.ErrorException.Should().BeOfType<IOException>();
        result.Response.ErrorMessage.Should().Contain("Connection reset during body read");
    }

    [Fact]
    public async Task Legacy_DownloadStreamAsync_and_DownloadDataAsync_return_error_body_when_SetErrorExceptionOnUnsuccessfulStatusCode_is_false() {
        var errorPayload = Encoding.UTF8.GetBytes("error-body-for-legacy-callers");

        using var client = new RestClient(
            new RestClientOptions("https://dummy.org") {
                SetErrorExceptionOnUnsuccessfulStatusCode = false,
                ConfigureMessageHandler = _ => new StaticResponseHandler(() => new HttpResponseMessage(HttpStatusCode.NotFound) {
                    Content = new ByteArrayContent(errorPayload)
                })
            }
        );

#if NET
        await using var stream = await client.DownloadStreamAsync(new RestRequest("missing"));
#else
        using var stream = await client.DownloadStreamAsync(new RestRequest("missing"));
#endif
        stream.Should().NotBeNull();
        var streamBytes = await stream!.ReadAsBytes(default);
        streamBytes.Should().Equal(errorPayload);

        var dataBytes = await client.DownloadDataAsync(new RestRequest("missing"));
        dataBytes.Should().Equal(errorPayload);
    }

    [Fact]
    public async Task Legacy_DownloadStreamAsync_does_not_buffer_error_body_or_run_AfterRequest_or_AdvancedResponseWriter() {
        var interceptor = new RecordingAfterRequestInterceptor();
        var bodyRead    = false;

        using var client = new RestClient(
            new RestClientOptions("https://dummy.org") {
                ThrowOnAnyError = true,
                Interceptors    = [interceptor],
                ConfigureMessageHandler = _ => new StaticResponseHandler(() => new HttpResponseMessage(HttpStatusCode.BadRequest) {
                    Content = new NonSeekableStreamContent(new ProbeStream(() => bodyRead = true))
                })
            }
        );

        var request = new RestRequest("fail") {
            AdvancedResponseWriter = (_, _) => new RestResponse()
        };

        var act = async () => await client.DownloadStreamAsync(request);
        await act.Should().ThrowAsync<HttpRequestException>();
        bodyRead.Should().BeFalse();
        interceptor.Called.Should().BeFalse();
    }

    [Fact]
    public async Task FinalizeResponseAsync_uses_executed_request_parameters_even_when_AdvancedResponseWriter_replaces_response() {
        var request = new RestRequest("params") {
            AdvancedResponseWriter = (_, _) => new RestResponse()
        };
        request.AddHeader("X-Request-Header", "req-value");

        using var client = new RestClient(
            new RestClientOptions("https://dummy.org") {
                ConfigureMessageHandler = _ => new StaticResponseHandler(() => new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = new StringContent("ok")
                })
            }
        );
        client.AddDefaultHeader("X-Default-Header", "def-value");

        var executeResponse = await client.ExecuteAsync(request);
        executeResponse.MergedParameters.Should().Contain(p => p.Name == "X-Request-Header" && (string?)p.Value == "req-value");
        executeResponse.MergedParameters.Should().Contain(p => p.Name == "X-Default-Header" && (string?)p.Value == "def-value");
    }

    [Fact]
    public async Task DownloadResult_disposes_http_response_and_replacement_stream_when_disposing_result_or_stream_or_on_error() {
        var content1     = new TrackingHttpContent("payload-1");
        var replacement1 = new TrackingMemoryStream("replacement-1");

        using var client1 = new RestClient(
            new RestClientOptions("https://dummy.org") {
                ConfigureMessageHandler = _ => new StaticResponseHandler(() => new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = content1
                })
            }
        );

        var request1 = new RestRequest("1") { ResponseWriter = _ => replacement1 };
        using (var result1 = await client1.DownloadAsync(request1)) {
            content1.Disposed.Should().BeFalse();
            replacement1.Disposed.Should().BeFalse();
        }
        content1.Disposed.Should().BeTrue();
        replacement1.Disposed.Should().BeTrue();

        var content2     = new TrackingHttpContent("payload-2");
        var replacement2 = new TrackingMemoryStream("replacement-2");
        using var client2 = new RestClient(
            new RestClientOptions("https://dummy.org") {
                ConfigureMessageHandler = _ => new StaticResponseHandler(() => new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = content2
                })
            }
        );

        var result2 = await client2.DownloadAsync(new RestRequest("2") { ResponseWriter = _ => replacement2 });
        result2.Stream!.Dispose();
        content2.Disposed.Should().BeTrue();
        replacement2.Disposed.Should().BeTrue();

        var content3     = new TrackingHttpContent("payload-3");
        var replacement3 = new TrackingMemoryStream("replacement-3");
        using var client3 = new RestClient(
            new RestClientOptions("https://dummy.org") {
                Interceptors            = [new ThrowingAfterRequestInterceptor()],
                ConfigureMessageHandler = _ => new StaticResponseHandler(() => new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = content3
                })
            }
        );

        var act3 = async () => await client3.DownloadAsync(new RestRequest("3") { ResponseWriter = _ => replacement3 });
        await act3.Should().ThrowAsync<InvalidOperationException>();
        content3.Disposed.Should().BeTrue();
        replacement3.Disposed.Should().BeTrue();
    }

    [Fact]
    public async Task Legacy_DownloadStreamAsync_disposes_http_response_when_caller_disposes_stream() {
        var content = new TrackingHttpContent("legacy-payload");

        using var client = new RestClient(
            new RestClientOptions("https://dummy.org") {
                ConfigureMessageHandler = _ => new StaticResponseHandler(() => new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = content
                })
            }
        );

        var stream = await client.DownloadStreamAsync(new RestRequest("legacy"));
        content.Disposed.Should().BeFalse();
        stream!.Dispose();
        content.Disposed.Should().BeTrue();
    }

#if NET
    [Fact]
    public async Task DownloadAsync_populates_trailing_headers_once_stream_reaches_eof() {
        using var client = new RestClient(
            new RestClientOptions("https://dummy.org") {
                ConfigureMessageHandler = _ => new StaticResponseHandler(() => {
                    var message = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("abc") };
                    message.TrailingHeaders.TryAddWithoutValidation("Digest", "sha-256=xyz");
                    return message;
                })
            }
        );

        using var result = await client.DownloadAsync(new RestRequest("trailers"));
        result.Response.TrailingHeaders.Should().BeEmpty();

        var bytes = await result.Stream!.ReadAsBytes(default);
        Encoding.UTF8.GetString(bytes).Should().Be("abc");
        result.Response.TrailingHeaders.Should().ContainSingle(h => h.Name == "Digest" && h.Value == "sha-256=xyz");
    }
#endif

    sealed class StaticResponseHandler(Func<HttpResponseMessage> factory) : HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(factory());
    }

    sealed class RecordingAfterRequestInterceptor : Interceptor {
        public bool Called { get; private set; }

        public override ValueTask AfterRequest(RestResponse response, CancellationToken cancellationToken) {
            Called = true;
            return base.AfterRequest(response, cancellationToken);
        }
    }

    sealed class ThrowingAfterRequestInterceptor : Interceptor {
        public override ValueTask AfterRequest(RestResponse response, CancellationToken cancellationToken)
            => throw new InvalidOperationException("AfterRequest failure");
    }

    sealed class NonSeekableStreamContent(Stream stream) : HttpContent {
        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult(stream);
#if NET
        protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) => Task.FromResult(stream);
#endif
        protected override Task SerializeToStreamAsync(Stream target, TransportContext? context) => stream.CopyToAsync(target);
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
    }

    sealed class GatedReadStream(byte[] payload, Task gate) : Stream {
        int _offset;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) {
            await gate.ConfigureAwait(false);
            var remaining = payload.Length - _offset;
            if (remaining <= 0) return 0;

            var toCopy = Math.Min(count, remaining);
            Array.Copy(payload, _offset, buffer, offset, toCopy);
            _offset += toCopy;
            return toCopy;
        }

        public override int Read(byte[] buffer, int offset, int count)
            => ReadAsync(buffer, offset, count, default).GetAwaiter().GetResult();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    sealed class TrackingRepeatingStream(byte fill, int totalBytes) : Stream {
        int _remaining = totalBytes;

        public int BytesRead { get; private set; }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) {
            if (_remaining <= 0) return 0;

            var toCopy = Math.Min(count, _remaining);
            for (var i = 0; i < toCopy; i++) buffer[offset + i] = fill;
            _remaining -= toCopy;
            BytesRead  += toCopy;
            return toCopy;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    sealed class BlockingReadStream : Stream {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) {
            var tcs = new TaskCompletionSource<int>();
            cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
            return tcs.Task;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    sealed class FaultingStream(Exception exception) : Stream {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw exception;
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => Task.FromException<int>(exception);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    sealed class ProbeStream(Action onRead) : Stream {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) {
            onRead();
            return 0;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    sealed class TrackingHttpContent(string payload) : StringContent(payload) {
        public bool Disposed { get; private set; }

        protected override void Dispose(bool disposing) {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    sealed class TrackingMemoryStream(string payload) : MemoryStream(Encoding.UTF8.GetBytes(payload)) {
        public bool Disposed { get; private set; }

        protected override void Dispose(bool disposing) {
            Disposed = true;
            base.Dispose(disposing);
        }
    }
}
