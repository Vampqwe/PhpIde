using MyPhpIde.Infrastructure.Services;

namespace MyPhpIde.Tests;

[TestClass]
public class PortManagerTests
{
    [TestMethod]
    public void IsPortAvailable_ReturnsFalseForInvalidPorts()
    {
        var manager = new PortManager();

        Assert.IsFalse(manager.IsPortAvailable(0));
        Assert.IsFalse(manager.IsPortAvailable(65536));
    }

    [TestMethod]
    public void FindAvailablePort_DoesNotReturnReservedPort()
    {
        var manager = new PortManager();
        int firstAvailable = manager.FindAvailablePort(49152);
        var reserved = new HashSet<int> { firstAvailable };

        int result = manager.FindAvailablePort(firstAvailable, reserved);

        Assert.AreNotEqual(firstAvailable, result);
    }
}
