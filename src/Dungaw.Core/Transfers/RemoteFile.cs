namespace Dungaw.Transfers;

/// What a server says about a file before it's downloaded: its name, size and
/// type, and whether it gives it in ranges (several connections) or only whole.
public sealed record RemoteFile(Uri FinalUrl, long? Size, string? MediaType, string Name, bool Ranges)
{
    /// One request for the file from byte 0; only its headers are read.
    public static async Task<RemoteFile> InspectAsync(TransferRequest request, CancellationToken cancel = default)
    {
        using var http = new Requester(request);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(request.ProbeTimeout);
        HttpResponseMessage? response = null;
        try
        {
            (response, var finalUrl) = await http.FollowAsync(request.Url, 0, null, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new TransferProblem($"the server refused it ({(int)response.StatusCode})");
            var headers = response.Content.Headers;
            bool ranges = (int)response.StatusCode == 206 && headers.ContentRange is { From: 0, Length: > 0 };
            long? size = ranges ? headers.ContentRange!.Length : headers.ContentLength is > 0 and var length ? length : null;
            var mediaType = headers.ContentType?.MediaType;
            return new RemoteFile(finalUrl, size, mediaType, FileNames.Suggest(finalUrl, headers.ContentDisposition, mediaType), ranges);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new TransferProblem("the server didn't answer in time");
        }
        catch (Exception e) when (e is HttpRequestException or IOException or RetryableException)
        {
            throw new TransferProblem("Dungaw couldn't reach the server");
        }
        finally { response?.Dispose(); }
    }
}
