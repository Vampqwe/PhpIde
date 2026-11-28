using System.IO;
using System.Text;
using MyPhpIde.Core.Models;
using MyPhpIde.Core.Services;
using Serilog;

namespace MyPhpIde.Infrastructure.Services;

public class ConfigGenerator
{
    private readonly string _generatedConfDir;

    public ConfigGenerator()
    {
        _generatedConfDir = Path.Combine(AppPaths.ConfDirectory, "generated");
        Directory.CreateDirectory(_generatedConfDir);
    }

    public string HttpdConfPath => Path.Combine(_generatedConfDir, "httpd.conf");
    public string PhpIniPath => Path.Combine(_generatedConfDir, "php.ini");
    public string MyIniPath => Path.Combine(_generatedConfDir, "my.ini");

    public void GenerateAll(ProjectManifest project, int phpMyAdminPort = 8081)
    {
        Directory.CreateDirectory(AppPaths.LogsDirectory);
        Directory.CreateDirectory(_generatedConfDir);

        GeneratePhpIni(project);
        GenerateHttpdConf(project, phpMyAdminPort);
        GenerateMyIni(project);

        Log.Information("Конфиги сгенерированы для проекта {ProjectName} (Apache:{ApachePort}, MySQL:{MySqlPort}, PHP:{PhpVersion})",
            project.Name, project.ApachePort, project.MySqlPort, project.PhpVersion);
    }

    public void GeneratePhpIni(ProjectManifest project)
    {
        string phpDir = AppPaths.ToUnixSlashes(AppPaths.GetPhpDirectory(project.PhpVersion));
        string extDir = $"{phpDir}/ext";
        string tempDir = AppPaths.ToUnixSlashes(Path.Combine(AppPaths.RuntimeDirectory, "temp"));
        string errorLog = AppPaths.ToUnixSlashes(Path.Combine(AppPaths.LogsDirectory, "php_error.log"));

        Directory.CreateDirectory(Path.Combine(AppPaths.RuntimeDirectory, "temp"));

        var sb = new StringBuilder();
        sb.AppendLine("[PHP]");
        sb.AppendLine("engine = On");
        sb.AppendLine("short_open_tag = Off");
        sb.AppendLine($"memory_limit = {project.MemoryLimit}");
        sb.AppendLine("max_execution_time = 120");
        sb.AppendLine($"upload_max_filesize = {project.UploadMaxFilesize}");
        sb.AppendLine($"post_max_size = {project.UploadMaxFilesize}");
        sb.AppendLine("display_errors = On");
        sb.AppendLine("display_startup_errors = On");
        sb.AppendLine("error_reporting = E_ALL");
        sb.AppendLine("log_errors = On");
        sb.AppendLine($"error_log = \"{errorLog}\"");
        sb.AppendLine($"extension_dir = \"{extDir}\"");
        sb.AppendLine($"upload_tmp_dir = \"{tempDir}\"");
        sb.AppendLine($"session.save_path = \"{tempDir}\"");
        sb.AppendLine($"date.timezone = \"{project.Timezone}\"");
        sb.AppendLine();
        sb.AppendLine("extension=curl");
        sb.AppendLine("extension=fileinfo");
        sb.AppendLine("extension=gd");
        sb.AppendLine("extension=intl");
        sb.AppendLine("extension=mbstring");
        sb.AppendLine("extension=mysqli");
        sb.AppendLine("extension=openssl");
        sb.AppendLine("extension=pdo_mysql");
        sb.AppendLine("extension=pdo_sqlite");
        sb.AppendLine("extension=zip");

        if (project.XdebugEnabled)
        {
            sb.AppendLine();
            sb.AppendLine("[Xdebug]");
            sb.AppendLine($"zend_extension = \"{extDir}/php_xdebug.dll\"");
            sb.AppendLine("xdebug.mode = debug,develop");
            sb.AppendLine("xdebug.start_with_request = trigger");
            sb.AppendLine("xdebug.client_host = 127.0.0.1");
            sb.AppendLine("xdebug.client_port = 9003");
        }

        File.WriteAllText(PhpIniPath, sb.ToString(), new UTF8Encoding(false));
    }

    public void GenerateHttpdConf(ProjectManifest project, int phpMyAdminPort)
    {
        string apacheDir = AppPaths.ToUnixSlashes(AppPaths.ApacheDirectory);
        string phpDir = AppPaths.ToUnixSlashes(AppPaths.GetPhpDirectory(project.PhpVersion));
        string phpIniDir = AppPaths.ToUnixSlashes(_generatedConfDir);
        string logsDir = AppPaths.ToUnixSlashes(AppPaths.LogsDirectory);
        string pmaDir = AppPaths.ToUnixSlashes(AppPaths.PhpMyAdminDirectory);

        string relDocRoot = project.DocumentRoot.TrimStart('/', '\\');
        string fullDocRoot = string.IsNullOrWhiteSpace(relDocRoot)
            ? project.RootPath
            : Path.Combine(project.RootPath, relDocRoot);

        if (!Directory.Exists(fullDocRoot))
            fullDocRoot = project.RootPath;

        string docRootUnix = AppPaths.ToUnixSlashes(fullDocRoot);
        string phpModuleDll = $"{phpDir}/php8apache2_4.dll";

        var sb = new StringBuilder();
        sb.AppendLine($"Define SRVROOT \"{apacheDir}\"");
        sb.AppendLine($"ServerRoot \"{apacheDir}\"");
        sb.AppendLine($"Listen 127.0.0.1:{project.ApachePort}");
        sb.AppendLine($"Listen 127.0.0.1:{phpMyAdminPort}");
        sb.AppendLine();
        sb.AppendLine("LoadModule access_compat_module modules/mod_access_compat.so");
        sb.AppendLine("LoadModule alias_module modules/mod_alias.so");
        sb.AppendLine("LoadModule authz_core_module modules/mod_authz_core.so");
        sb.AppendLine("LoadModule authz_host_module modules/mod_authz_host.so");
        sb.AppendLine("LoadModule dir_module modules/mod_dir.so");
        sb.AppendLine("LoadModule env_module modules/mod_env.so");
        sb.AppendLine("LoadModule headers_module modules/mod_headers.so");
        sb.AppendLine("LoadModule log_config_module modules/mod_log_config.so");
        sb.AppendLine("LoadModule mime_module modules/mod_mime.so");
        sb.AppendLine("LoadModule rewrite_module modules/mod_rewrite.so");
        sb.AppendLine("LoadModule setenvif_module modules/mod_setenvif.so");
        sb.AppendLine($"LoadFile \"{phpDir}/php8ts.dll\"");
        sb.AppendLine($"LoadModule php_module \"{phpModuleDll}\"");
        sb.AppendLine();
        sb.AppendLine($"PHPIniDir \"{phpIniDir}\"");
        sb.AppendLine("AddType application/x-httpd-php .php");
        sb.AppendLine("DirectoryIndex index.php index.html");
        sb.AppendLine("TypesConfig conf/mime.types");
        sb.AppendLine();
        sb.AppendLine($"ErrorLog \"{logsDir}/apache_error.log\"");
        sb.AppendLine("LogLevel warn");
        sb.AppendLine($"CustomLog \"{logsDir}/apache_access.log\" common");
        sb.AppendLine();
        sb.AppendLine($"<VirtualHost 127.0.0.1:{project.ApachePort}>");
        sb.AppendLine($"    DocumentRoot \"{docRootUnix}\"");
        sb.AppendLine($"    ServerName localhost:{project.ApachePort}");
        sb.AppendLine($"    <Directory \"{docRootUnix}\">");
        sb.AppendLine("        Options Indexes FollowSymLinks");
        sb.AppendLine("        AllowOverride All");
        sb.AppendLine("        Require all granted");
        sb.AppendLine("    </Directory>");
        sb.AppendLine("</VirtualHost>");
        sb.AppendLine();
        sb.AppendLine($"<VirtualHost 127.0.0.1:{phpMyAdminPort}>");
        sb.AppendLine($"    DocumentRoot \"{pmaDir}\"");
        sb.AppendLine($"    ServerName localhost:{phpMyAdminPort}");
        sb.AppendLine($"    <Directory \"{pmaDir}\">");
        sb.AppendLine("        Options Indexes FollowSymLinks");
        sb.AppendLine("        AllowOverride All");
        sb.AppendLine("        Require all granted");
        sb.AppendLine("    </Directory>");
        sb.AppendLine("</VirtualHost>");

        File.WriteAllText(HttpdConfPath, sb.ToString(), new UTF8Encoding(false));
    }

    public void GenerateMyIni(ProjectManifest project)
    {
        string mariaDir = AppPaths.ToUnixSlashes(AppPaths.MariaDbDirectory);
        string dataDir = AppPaths.ToUnixSlashes(Path.Combine(AppPaths.MariaDbDirectory, "data"));
        string errorLog = AppPaths.ToUnixSlashes(Path.Combine(AppPaths.LogsDirectory, "mariadb_error.log"));

        var sb = new StringBuilder();
        sb.AppendLine("[mysqld]");
        sb.AppendLine($"basedir=\"{mariaDir}\"");
        sb.AppendLine($"datadir=\"{dataDir}\"");
        sb.AppendLine($"port={project.MySqlPort}");
        sb.AppendLine("bind-address=127.0.0.1");
        sb.AppendLine($"log-error=\"{errorLog}\"");
        sb.AppendLine("character-set-server=utf8mb4");
        sb.AppendLine("collation-server=utf8mb4_unicode_ci");
        sb.AppendLine("default-storage-engine=InnoDB");
        sb.AppendLine("skip-name-resolve");
        sb.AppendLine();
        sb.AppendLine("[client]");
        sb.AppendLine($"port={project.MySqlPort}");
        sb.AppendLine("default-character-set=utf8mb4");

                File.WriteAllText(MyIniPath, sb.ToString(), new UTF8Encoding(false));

        // Синхронизируем актуальный порт MySQL в config.inc.php встроенного phpMyAdmin
        string pmaConfigPath = Path.Combine(AppPaths.PhpMyAdminDirectory, "config.inc.php");
        if (File.Exists(pmaConfigPath))
        {
            string pmaText = File.ReadAllText(pmaConfigPath, Encoding.UTF8);
            pmaText = System.Text.RegularExpressions.Regex.Replace(pmaText, @"\['port'\]\s*=\s*'\d+'", $"['port'] = '{project.MySqlPort}'");
            File.WriteAllText(pmaConfigPath, pmaText, new UTF8Encoding(false));
        }
    }
}




