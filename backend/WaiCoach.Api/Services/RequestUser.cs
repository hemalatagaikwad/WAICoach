namespace WaiCoach.Api.Services;

/// <summary>
/// POC current-user resolution until Entra/Teams SSO is added.
/// Order: explicit query/body userId, then X-User-Id header, then seeded demo learner.
/// </summary>
public static class RequestUser
{
    public const string UserIdHeader = "X-User-Id";
    public static readonly Guid DefaultUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public static Guid Resolve(Guid? userId)
        => userId is null || userId == Guid.Empty ? DefaultUserId : userId.Value;

    public static Guid Resolve(HttpRequest request, Guid? userId = null)
    {
        if (userId is not null && userId != Guid.Empty)
        {
            return userId.Value;
        }

        if (request.Headers.TryGetValue(UserIdHeader, out var header)
            && Guid.TryParse(header.ToString(), out var fromHeader)
            && fromHeader != Guid.Empty)
        {
            return fromHeader;
        }

        return DefaultUserId;
    }
}
