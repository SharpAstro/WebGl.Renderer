using System.Reflection;
using Shouldly;
using Xunit;

namespace WebGl.Renderer.Tests;

public class StaticAssetsTests
{
    // The Razor SDK serves this library's wwwroot at _content/$(PackageId)/ (StaticWebAssetBasePath's default), and the
    // library imports its own modules by StaticAssets.BasePath, so the two must agree. The csproj bakes PackageId in as
    // assembly metadata for this test.
    [Fact]
    public void BasePathIsWhereTheSdkServesThePackage()
    {
        var packageId = typeof(StaticAssets).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "PackageId").Value;
        StaticAssets.BasePath.ShouldBe("_content/" + packageId);
    }

    [Fact]
    public void VersionedIsTheFileUnderTheBasePathWithAVersionQuery()
    {
        StaticAssets.Versioned("webgl-canvas.js").ShouldStartWith("_content/SharpAstro.WebGl/webgl-canvas.js?v=");
    }
}
