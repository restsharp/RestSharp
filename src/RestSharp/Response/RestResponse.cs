//   Copyright (c) .NET Foundation and Contributors
//
//   Licensed under the Apache License, Version 2.0 (the "License");
//   you may not use this file except in compliance with the License.
//   You may obtain a copy of the License at
//
//     http://www.apache.org/licenses/LICENSE-2.0
//
//   Unless required by applicable law or agreed to in writing, software
//   distributed under the License is distributed on an "AS IS" BASIS,
//   WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
//   See the License for the specific language governing permissions and
//   limitations under the License. 

using System.Diagnostics;
using RestSharp.Extensions;

// ReSharper disable SuggestBaseTypeForParameter

namespace RestSharp;

/// <summary>
/// Container for data sent back from API including deserialized data
/// </summary>
/// <typeparam name="T">Type of data to deserialize to</typeparam>
[GenerateClone(BaseType = typeof(RestResponse), Name = "FromResponse")]
[DebuggerDisplay($"{{{nameof(DebuggerDisplay)}()}}")]
public partial class RestResponse<T>(RestRequest request) : RestResponse(request) {
    /// <summary>
    /// Deserialized entity data
    /// </summary>
    public T? Data { get; set; }
}

/// <summary>
/// Container for data sent back from API
/// </summary>
[DebuggerDisplay($"{{{nameof(DebuggerDisplay)}()}}")]
public class RestResponse(RestRequest request) : RestResponseBase(request) {
    internal static async Task<RestResponse> FromHttpResponse(
        HttpResponseMessage       httpResponse,
        RestRequest               request,
        ReadOnlyRestClientOptions options,
        CookieCollection?         cookieCollection,
        CancellationToken         cancellationToken
    ) {
        return request.AdvancedResponseWriter?.Invoke(httpResponse, request) ?? await GetDefaultResponse().ConfigureAwait(false);

        async Task<RestResponse> GetDefaultResponse() {
#if NET
            await using var stream = await httpResponse.ReadResponseStream(request.ResponseWriter, cancellationToken).ConfigureAwait(false);
#else
            using var stream = await httpResponse.ReadResponseStream(request.ResponseWriter, cancellationToken).ConfigureAwait(false);
#endif

            var bytes   = stream == null ? null : await stream.ReadAsBytes(cancellationToken).ConfigureAwait(false);
            var content = bytes == null ? null : await httpResponse.GetResponseString(bytes, options.Encoding).ConfigureAwait(false);

            return FromHttpResponseHeaders(
                httpResponse,
                request,
                options,
                cookieCollection,
                bytes,
                content
#if NET
              , httpResponse.TrailingHeaders.GetHeaderParameters()
#endif
            );
        }
    }

    internal static RestResponse FromHttpResponseHeaders(
        HttpResponseMessage                   httpResponse,
        RestRequest                           request,
        ReadOnlyRestClientOptions             options,
        CookieCollection?                     cookieCollection,
        byte[]?                               bytes           = null,
        string?                               content         = null,
        IReadOnlyCollection<HeaderParameter>? trailingHeaders = null
    ) => new(request) {
        Content             = content,
        ContentEncoding     = httpResponse.Content?.Headers.ContentEncoding ?? Array.Empty<string>(),
        ContentHeaders      = httpResponse.Content?.Headers.GetHeaderParameters(),
        ContentLength       = httpResponse.Content?.Headers.ContentLength,
        ContentType         = httpResponse.Content?.Headers.ContentType?.MediaType,
        Cookies             = cookieCollection,
        ErrorException      = httpResponse.MaybeException(options.SetErrorExceptionOnUnsuccessfulStatusCode),
        Headers             = httpResponse.Headers.GetHeaderParameters(),
        IsSuccessStatusCode = httpResponse.IsSuccessStatusCode,
        RawBytes            = bytes,
        ResponseStatus      = options.CalculateResponseStatus(httpResponse),
        ResponseUri         = GetResponseUri(httpResponse),
        RootElement         = request.RootElement,
        Server              = httpResponse.Headers.Server.ToString(),
        StatusCode          = httpResponse.StatusCode,
        StatusDescription   = httpResponse.ReasonPhrase,
        TrailingHeaders     = trailingHeaders ?? Array.Empty<HeaderParameter>(),
        Version             = httpResponse.RequestMessage?.Version
    };

    public RestResponse() : this(new()) { }

    static Uri? GetResponseUri(HttpResponseMessage httpResponse) {
        var requestUri = httpResponse.RequestMessage?.RequestUri;

        if ((int)httpResponse.StatusCode is >= 300 and < 400
            && httpResponse.Headers.Location is { } location) {
            return location.IsAbsoluteUri || requestUri == null
                ? location
                : new Uri(requestUri, location);
        }

        return requestUri;
    }
}

public delegate ResponseStatus CalculateResponseStatus(HttpResponseMessage httpResponse);
