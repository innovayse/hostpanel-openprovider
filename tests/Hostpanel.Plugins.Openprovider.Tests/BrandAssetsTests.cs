using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Hostpanel.Plugins.Openprovider.Tests.Support;

namespace Hostpanel.Plugins.Openprovider.Tests;

/// <summary>
/// The Openprovider logo is the official one, unaltered, wherever the repository shows it.
/// </summary>
public sealed class BrandAssetsTests
{
    /// <summary>
    /// The SHA-256 of the logo's paths, each written as its fill, a bar, its path data and a line feed, in the order
    /// the official file lists them. It pins the path data and the colors of the file the logo was taken from, so a
    /// redrawn or recolored logo fails.
    /// </summary>
    private const string OfficialLogoDigest = "287dcaedd0b9d71f146aaadffb778f97be94de004beb4be2ee6b672caba99447";

    /// <summary>
    /// The number of paths of the official logo.
    /// </summary>
    private const int OfficialPathCount = 14;

    /// <summary>
    /// The design sources that show the logo.
    /// </summary>
    private static readonly string[] DesignSources =
    [
        "openprovider-cover.svg",
        "openprovider-1-hero.svg",
        "openprovider-3-domain.svg",
    ];

    /// <summary>
    /// Reads the paths of an SVG file that carry the logo: every path with a fill.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>The fill and path data of each path, in order.</returns>
    private static List<(string Fill, string Data)> LogoPaths(string path)
    {
        // XDocument.Load refuses a DTD by default, so the file cannot pull in anything external.
        return XDocument.Load(path).Descendants()
            .Where(element => element.Name.LocalName == "path" && element.Attribute("fill") is not null)
            .Select(element => (element.Attribute("fill")!.Value, element.Attribute("d")?.Value ?? string.Empty))
            .ToList();
    }

    /// <summary>
    /// Hashes the logo paths the way <see cref="OfficialLogoDigest"/> was made.
    /// </summary>
    /// <param name="paths">The paths.</param>
    /// <returns>The lower case hexadecimal digest.</returns>
    private static string Digest(IEnumerable<(string Fill, string Data)> paths)
    {
        var text = string.Concat(paths.Select(p => p.Fill + "|" + p.Data + "\n"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }

    /// <summary>
    /// The icon is the official logo with a role and a title added to its root, on a plain background that the light logo needs, and nothing active in it.
    /// </summary>
    [Fact]
    public void Icon_TheFile_IsTheOfficialLogoWithARoleAndATitleAdded()
    {
        var iconPath = RepositoryFiles.ProjectPath("assets", "icon.svg");
        var root = XDocument.Load(iconPath).Root ?? throw new InvalidOperationException("The icon has no root.");

        Assert.Equal(
            new[] { "fill=none", "height=48", "role=img", "viewBox=0 0 165 48", "width=165", "xmlns=http://www.w3.org/2000/svg" },
            root.Attributes().Select(attribute => $"{attribute.Name.LocalName}={attribute.Value}").Order().ToArray());
        Assert.Equal("title", root.Elements().First().Name.LocalName);
        Assert.Equal("Openprovider", root.Elements().First().Value);
        Assert.DoesNotContain(
            root.Descendants(),
            element => element.Name.LocalName is "script" or "foreignObject" or "image" or "use");
        var paths = LogoPaths(iconPath);
        Assert.Equal(OfficialPathCount, paths.Count);
        Assert.Equal(OfficialLogoDigest, Digest(paths));
    }

    /// <summary>
    /// Every design source carries the official path data unchanged.
    /// </summary>
    [Fact]
    public void DesignSources_TheLogo_IsTheOfficialPathDataUnchanged()
    {
        foreach (var name in DesignSources)
        {
            Assert.Equal(OfficialLogoDigest, Digest(LogoPaths(RepositoryFiles.Path("design", name))));
        }
    }

    /// <summary>
    /// The readme names where the logo came from.
    /// </summary>
    [Fact]
    public void Readme_TheBrandSection_NamesTheSourceOfTheLogo()
    {
        var readme = File.ReadAllText(RepositoryFiles.Path("README.md"));

        Assert.Contains(
            "https://www.openprovider.com/images/op-logo-new.svg",
            readme,
            StringComparison.Ordinal);
    }
}
