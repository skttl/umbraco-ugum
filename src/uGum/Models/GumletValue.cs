namespace uGum.Models;

public class GumletValue
{
    public Guid? JobId { get; set; }
    public string? Sha256 { get; set; }
    public bool Failed { get; set; }
    public string? Src { get; set; }
    public string? GumletAssetId { get; set; }
    public string? PlaybackUrl { get; set; }
}
