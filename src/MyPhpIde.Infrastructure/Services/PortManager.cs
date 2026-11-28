using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;

namespace MyPhpIde.Infrastructure.Services;

public class PortManager
{
    public bool IsPortAvailable(int port)
    {
        if (port < 1 || port > 65535)
            return false;

        var ipProperties = IPGlobalProperties.GetIPGlobalProperties();

        if (ipProperties.GetActiveTcpListeners().Any(endpoint => endpoint.Port == port))
            return false;

        if (ipProperties.GetActiveTcpConnections().Any(conn => conn.LocalEndPoint.Port == port))
            return false;

        return true;
    }

    public int FindAvailablePort(int preferredPort, HashSet<int>? reservedPorts = null)
    {
        int port = preferredPort;
        while (port <= 65535)
        {
            bool isReserved = reservedPorts != null && reservedPorts.Contains(port);
            if (!isReserved && IsPortAvailable(port))
            {
                return port;
            }
            port++;
        }

        throw new System.InvalidOperationException($"Не удалось найти свободный порт, начиная с {preferredPort}.");
    }
}
