using System.Net.Http.Headers;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

internal static class GraphHttpAdapter
{
    public static async Task<HttpRequestMessage> ToRequestMessageAsync(HttpRequest request)
    {
        var uri = new Uri($"{request.Scheme}://{request.Host}{request.PathBase}{request.Path}{request.QueryString}");
        var message = new HttpRequestMessage(new HttpMethod(request.Method), uri);

        if (request.ContentLength is > 0 || request.Body.CanRead)
        {
            var body = new MemoryStream();
            await request.Body.CopyToAsync(body).ConfigureAwait(false);
            body.Position = 0;
            message.Content = new StreamContent(body);
            if (!string.IsNullOrWhiteSpace(request.ContentType)
                && MediaTypeHeaderValue.TryParse(request.ContentType, out var contentType))
            {
                message.Content.Headers.ContentType = contentType;
            }
        }

        foreach (var header in request.Headers)
        {
            if (!message.Headers.TryAddWithoutValidation(header.Key, header.Value.AsEnumerable())
                && message.Content is not null)
            {
                message.Content.Headers.TryAddWithoutValidation(header.Key, header.Value.AsEnumerable());
            }
        }

        return message;
    }

    public static async Task WriteResponseAsync(HttpContext context, HttpResponseMessage response)
    {
        context.Response.StatusCode = (int)response.StatusCode;
        foreach (var header in response.Headers)
        {
            context.Response.Headers[header.Key] = header.Value.ToArray();
        }

        if (response.Content is not null)
        {
            foreach (var header in response.Content.Headers)
            {
                context.Response.Headers[header.Key] = header.Value.ToArray();
            }

            await response.Content.CopyToAsync(context.Response.Body).ConfigureAwait(false);
        }
    }
}
