using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Meta.Media;

public static class MediaStorageExtensions
{
    public const string SectionName = "MediaStorage";

    public static IHostApplicationBuilder AddMediaStorage(this IHostApplicationBuilder builder)
    {
        builder.Services.AddOptions<MediaStorageOptions>()
               .Bind(builder.Configuration.GetSection(SectionName))
               .Validate(options => string.IsNullOrWhiteSpace(options.RootPath) == false,
                   $"{SectionName}:RootPath is not set (the media folder shared by the hosts)")
               .ValidateOnStart();

        builder.Services.AddSingleton<IMediaStorage, MediaStorage>();
        builder.Services.AddSingleton<SuggestionInbox>();
        return builder;
    }
}
