using Sailfold.Gateway;
using Xunit;

namespace Sailfold.Tests;

public class BrandAssetsTests
{
    [Fact]
    public void Server_info_shows_Sailfold_with_svg_and_png_icons_as_data_uris()
    {
        var info = BrandAssets.ServerInfo("https://example.test");
        Assert.Equal("https://example.test", info.WebsiteUrl);
        Assert.Equal("Sailfold", info.Name);
        Assert.Equal("Sailfold", info.Title);
        var icons = info.Icons!;
        Assert.Equal(2, icons.Count);
        Assert.All(icons, i => Assert.StartsWith($"data:{i.MimeType};base64,", i.Source));
        Assert.Contains(icons, i => i.MimeType == "image/svg+xml");
        Assert.Contains(icons, i => i.MimeType == "image/png");
    }

    [Fact]
    public void Embedded_files_are_real_images()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        foreach (
            var name in new[]
            {
                "icon-256.png",
                "icon-512.png",
                "apple-touch-icon.png",
            }
        )
            Assert.Equal(png, BrandAssets.Bytes(name).Take(4));
        Assert.Equal(new byte[] { 0, 0, 1, 0 }, BrandAssets.Bytes("favicon.ico").Take(4));
        Assert.StartsWith(
            "<svg",
            System.Text.Encoding.UTF8.GetString(BrandAssets.Bytes("icon.svg"))
        );
    }

    /// <summary>The public page explains the project, links the repository and promises nothing it does not do.</summary>
    [Fact]
    public void Landing_page_explains_the_project_and_links_the_public_repository()
    {
        var page = BrandAssets.LandingPage;

        Assert.Contains("<title>Sailfold", page);
        Assert.Contains("href=\"https://github.com/jakehayes12798/sailfold\"", page);
        Assert.Contains("no signup form", page);
        Assert.Contains("does not request or accept health records", page);
        Assert.Contains("not a healthcare provider", page);
        Assert.DoesNotContain("GuardianEye", page);
    }

    /// <summary>The served SVGs are the approved Sailfold masters, not hand-edited or left over copies.</summary>
    [Theory]
    [InlineData("icon.svg", "icon.svg")]
    [InlineData("favicon.svg", "mark-tiny.svg")]
    [InlineData("lockup.svg", "lockup.svg")]
    [InlineData("lockup-dark.svg", "lockup-dark.svg")]
    public void Served_svgs_match_the_Sailfold_masters(string served, string master)
    {
        var expected = File.ReadAllBytes(
            Path.Combine(TestRepository.Root(), "docs", "brand", "sailfold", master)
        );

        Assert.Equal(expected, BrandAssets.Bytes(served));
    }

    /// <summary>The page is static: no forms, scripts, trackers or assets from another host.</summary>
    [Fact]
    public void Landing_page_is_static_with_no_forms_scripts_or_external_assets()
    {
        var page = BrandAssets.LandingPage;

        Assert.DoesNotContain("<form", page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<input", page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<script", page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<iframe", page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("@import", page, StringComparison.OrdinalIgnoreCase);
        var externalAssets = System.Text.RegularExpressions.Regex.Matches(
            page,
            "(?:src|srcset)=\"https?:|<link[^>]+href=\"https?:|url\\(\\s*['\"]?https?:",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase
        );
        Assert.Empty(externalAssets);
    }

    /// <summary>Everything the page loads from the Gateway is a brand asset the Gateway actually serves.</summary>
    [Fact]
    public void Landing_page_only_references_served_brand_assets()
    {
        var page = BrandAssets.LandingPage;

        foreach (var asset in new[] { "/favicon.svg", "/favicon.ico", "/apple-touch-icon.png" })
            Assert.Contains($"href=\"{asset}\"", page);
        Assert.Contains("src=\"/lockup.svg\"", page);
        Assert.Contains("srcset=\"/lockup-dark.svg\"", page);
    }
}
