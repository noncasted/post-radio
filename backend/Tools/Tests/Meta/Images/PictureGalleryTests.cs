using Common;
using FluentAssertions;
using Infrastructure;
using Meta.Images;
using Meta.Media;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Tests.Fixtures;
using Xunit;

namespace Tests.Meta.Images;

[Collection(nameof(OrleansIntegrationCollection))]
public class PictureGalleryTests(OrleansTestClusterFixture fixture)
    : IntegrationTestBase<OrleansTestClusterFixture>(fixture)
{
    [Fact]
    public async Task Refresh_ArchiveAndRestore_PreservesGrainId()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var storage = new MediaStorage(Options.Create(new MediaStorageOptions { RootPath = root.FullName }),
                NullLogger<MediaStorage>.Instance);
            var metadata = new ImageMetadataService(storage, GetSiloService<IOrleans>());
            var gallery = new PictureGallery(metadata, storage, NullLogger<PictureGallery>.Instance);
            using var stream = new MemoryStream([1, 2, 3]);
            var file = await storage.SaveImage("Фон 01.jpg", stream);

            await gallery.Refresh(await storage.GetImages());
            var picture = gallery.Pictures.Should().ContainSingle().Which;
            picture.Id.Should().NotBeEmpty();
            picture.Url.Should().Be(storage.GetImageUrl(file.Key));
            await metadata.RecordResolution(picture.Id, 1280, 720);

            await storage.MoveImages([file.Key], ImageLocation.Archive);
            await gallery.Refresh(await storage.GetImages());
            gallery.Pictures.Should().BeEmpty();

            await storage.MoveImages([file.Key], ImageLocation.Active);
            await gallery.Refresh(await storage.GetImages());
            gallery.Pictures.Should().ContainSingle().Which.Should().Be(picture with { Width = 1280, Height = 720 });
        }
        finally
        {
            root.Delete(true);
        }
    }
}
