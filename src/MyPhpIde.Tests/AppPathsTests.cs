using MyPhpIde.Core.Services;

namespace MyPhpIde.Tests;

[TestClass]
public class AppPathsTests
{
    [TestMethod]
    public void ToUnixSlashes_ReplacesBackslashes()
    {
        string result = AppPaths.ToUnixSlashes(@"C:\Server\PhpIde\runtime");

        Assert.AreEqual("C:/Server/PhpIde/runtime", result);
    }

    [TestMethod]
    public void GetPhpDirectory_UsesPortableRuntimeLayout()
    {
        string result = AppPaths.GetPhpDirectory("8.4");

        Assert.AreEqual(
            Path.Combine(AppPaths.RuntimeDirectory, "php-8.4"),
            result);
    }
}
