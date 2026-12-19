using System.Threading.RateLimiting;
using Infrastructure.Telemetry;

namespace Frontend;

internal static class PublicRateLimit
{
    public static void AddPublicRateLimit(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = IsSuggestion(context.HttpContext) ? "60" : "5";
                context.HttpContext.Response.Headers.CacheControl = "no-store";
                return ValueTask.CompletedTask;
            };
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                if (TelemetryInstrumentation.IsHealthCheck(context.Request.Path))
                    return RateLimitPartition.GetNoLimiter("health");

                var address = context.Connection.RemoteIpAddress;
                var key = address?.MapToIPv6().ToString() ?? "unknown";
                if (IsSuggestion(context))
                    return RateLimitPartition.GetFixedWindowLimiter("suggestions:" + key, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 5,
                        Window = TimeSpan.FromMinutes(1)
                    });

                return RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = 49,
                    Window = TimeSpan.FromSeconds(5),
                    SegmentsPerWindow = 10,
                    QueueLimit = 0
                });
            });
        });
    }

    private static bool IsSuggestion(HttpContext context) =>
        HttpMethods.IsPost(context.Request.Method) && context.Request.Path.StartsWithSegments("/api/radio/suggestions");
}
