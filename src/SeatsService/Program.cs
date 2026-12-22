using Microsoft.AspNetCore.Server.Kestrel.Core;
using SeatsService;

SeatsApp.Build(args).Run();

public static class SeatsApp
{
    // The tests also call Build. They pass their own store to keep the data while the service is "down".
    public static WebApplication Build(string[] args, SeatStore? store = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory
        });
        builder.Configuration.AddJsonFile("assignment-config.json", optional: false);

        // gRPC needs HTTP/2. There is no TLS inside the cluster, so this is h2c.
        var port = builder.Configuration.GetValue("GRPC_PORT", 5001);
        builder.WebHost.ConfigureKestrel(k => k.ListenAnyIP(port, o => o.Protocols = HttpProtocols.Http2));

        var courses = builder.Configuration.GetSection("resources").Get<Course[]>()
            ?? throw new InvalidOperationException("assignment-config.json has no resources.");
        builder.Services.AddSingleton(store ?? new SeatStore(courses));
        builder.Services.AddGrpc();
        builder.Services.AddGrpcHealthChecks().AddCheck("ready", () => Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy());

        var app = builder.Build();
        app.MapGrpcService<SeatsGrpcService>();
        app.MapGrpcHealthChecksService(); // used by the Kubernetes probes
        return app;
    }
}
