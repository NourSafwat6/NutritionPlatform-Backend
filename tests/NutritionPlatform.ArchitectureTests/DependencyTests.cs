using System.Xml.Linq;

namespace NutritionPlatform.ArchitectureTests;

public class DependencyTests
{
    [Theory]
    [InlineData("Domain", "")]
    [InlineData("Application", "Domain")]
    [InlineData("Infrastructure", "Application,Domain")]
    [InlineData("Api", "Application,Infrastructure")]
    public void LayerReferencesAreExplicit(string layer, string allowed)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "NutritionPlatform.slnx")))
            root = root.Parent;
        Assert.NotNull(root);
        var name = "NutritionPlatform." + layer;
        var project = XDocument.Load(Path.Combine(root.FullName, "src", name, name + ".csproj"));
        var references = project.Descendants("ProjectReference")
            .Select(r => Path.GetFileNameWithoutExtension(r.Attribute("Include")!.Value)).Order();
        Assert.Equal(allowed.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => "NutritionPlatform." + s).Order(), references);
        if (layer == "Domain")
            Assert.Empty(project.Descendants("PackageReference"));
    }
}
