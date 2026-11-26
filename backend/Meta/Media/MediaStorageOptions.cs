namespace Meta.Media;

public class MediaStorageOptions
{
    // MediaStorage:RootPath, required (AddMediaStorage validates it at the start): the folder every host of the
    // deploy shares (the media volume), never a default under the binaries of one host.
    public string RootPath { get; init; } = "";
}
