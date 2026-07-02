using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using WgObfuscator.Core;
using WgObfuscator.Daemon;

// ---- CLI: --help ---------------------------------------------------------
if (args.Contains("--help") || args.Contains("-h"))
{
    PrintHelp();
    return;
}

// ---- optional explicit config file --------------------------------------
string? configFile = GetArgValue(args, "--config") ?? Environment.GetEnvironmentVariable("WGOBFS_CONFIG");

var switchMappings = new Dictionary<string, string>
{
    ["-m"] = "Proxy:Mode",
    ["--mode"] = "Proxy:Mode",
    ["--listen"] = "Proxy:ListenAddress",
    ["-l"] = "Proxy:ListenPort",
    ["--listen-port"] = "Proxy:ListenPort",
    ["--remote"] = "Proxy:RemoteAddress",
    ["-r"] = "Proxy:RemotePort",
    ["--remote-port"] = "Proxy:RemotePort",
    ["--transform"] = "Proxy:Transform",
    ["-k"] = "Proxy:PreSharedKey",
    ["--key"] = "Proxy:PreSharedKey",
    ["--padding"] = "Proxy:MaxPadding",
    ["--idle-timeout"] = "Proxy:IdleTimeoutSeconds",
};

var host = Host.CreateDefaultBuilder(args)
    .UseSystemd()          // Linux: Type=notify support (sd_notify READY/WATCHDOG). No-op elsewhere.
    .UseWindowsService()   // Windows: run as a Windows Service. No-op elsewhere.
    .ConfigureAppConfiguration((_, config) =>
    {
        config.Sources.Clear();
        config.AddJsonFile("appsettings.json", optional: true, reloadOnChange: false);
        if (!string.IsNullOrEmpty(configFile))
            config.AddJsonFile(configFile, optional: false, reloadOnChange: false);
        config.AddEnvironmentVariables(prefix: "WGOBFS_");
        config.AddCommandLine(args, switchMappings);
    })
    .ConfigureServices((ctx, services) =>
    {
        services.Configure<ProxyOptions>(ctx.Configuration.GetSection("Proxy"));
        services.AddHostedService<ProxyHostedService>();
    })
    .Build();

await host.RunAsync();

static string? GetArgValue(string[] args, string name)
{
    for (int i = 0; i < args.Length - 1; i++)
        if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            return args[i + 1];
    return null;
}

static void PrintHelp() => Console.WriteLine(
    """
    wgobfs - WireGuard UDP obfuscation proxy

    Usage:
      wgobfs [--config <file.json>] [options]

    Options (override appsettings.json / config file / env WGOBFS_*):
      -m, --mode          Client | Server
      -l, --listen-port   local UDP port to listen on
          --listen        local bind address (default 127.0.0.1 client / 0.0.0.0 server)
      -r, --remote-port   destination UDP port
          --remote        destination host/ip
          --transform     xor | simplexor | none  (default xor)
      -k, --key           pre-shared key (both ends must match)
          --padding       max random padding bytes per packet (default 0)
          --idle-timeout  server: idle session timeout in seconds (default 120)
          --config        path to a JSON config file

    Examples:
      wgobfs --mode Server --listen 0.0.0.0 --listen-port 443 \
             --remote 127.0.0.1 --remote-port 51820 --key "s3cr3t"
      wgobfs --mode Client --listen 127.0.0.1 --listen-port 51820 \
             --remote vps.example.com --remote-port 443 --key "s3cr3t"
    """);
