using MyPhpIde.Core.Models;

namespace MyPhpIde.Tests;

[TestClass]
public class ProjectManifestTests
{
    [TestMethod]
    public void SaveAndLoad_PreservesProjectSettings()
    {
        string filePath = Path.Combine(
            Path.GetTempPath(),
            $"PhpIde-{Guid.NewGuid():N}.phpideproj");

        try
        {
            var manifest = new ProjectManifest
            {
                Name = "test_project",
                RootPath = @"C:\projects\test_project",
                PhpVersion = "8.4",
                ApachePort = 8090,
                MySqlPort = 3310,
                DocumentRoot = "/public",
                XdebugEnabled = true
            };

            manifest.Save(filePath);
            ProjectManifest? loaded = ProjectManifest.Load(filePath);

            Assert.IsNotNull(loaded);
            Assert.AreEqual(manifest.Name, loaded.Name);
            Assert.AreEqual(manifest.RootPath, loaded.RootPath);
            Assert.AreEqual(manifest.PhpVersion, loaded.PhpVersion);
            Assert.AreEqual(manifest.ApachePort, loaded.ApachePort);
            Assert.AreEqual(manifest.MySqlPort, loaded.MySqlPort);
            Assert.AreEqual(manifest.DocumentRoot, loaded.DocumentRoot);
            Assert.AreEqual(manifest.XdebugEnabled, loaded.XdebugEnabled);
        }
        finally
        {
            if (File.Exists(filePath))
                File.Delete(filePath);
        }
    }

    [TestMethod]
    public void Load_MissingFileReturnsNull()
    {
        string filePath = Path.Combine(
            Path.GetTempPath(),
            $"PhpIde-missing-{Guid.NewGuid():N}.phpideproj");

        Assert.IsNull(ProjectManifest.Load(filePath));
    }
}
