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
                context.HttpContext.Response.Headers.RetryAfter = "5";
                context.HttpContext.Response.Headers.CacheControl = "no-store";
                return ValueTask.CompletedTask;
            };
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                if (TelemetryInstrumentation.IsHealthCheck(context.Request.Path))
                    return RateLimitPartition.GetNoLimiter("health");

                var address = context.Connection.RemoteIpAddress;
                var key = address?.MapToIPv6().ToString() ?? "unknown";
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
}
