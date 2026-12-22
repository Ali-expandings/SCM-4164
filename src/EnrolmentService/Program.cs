using System.Text;
using CoreWCF;
using CoreWCF.Configuration;
using CoreWCF.Description;
using EnrolmentService;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;

EnrolmentApp.Build(args).Run();

public static class EnrolmentApp
{
    public const string Issuer = "scm-4164-issuer";
    public const string Audience = "scm-4164-api";

    public static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory
        });
        var config = builder.Configuration;
        config.AddJsonFile("assignment-config.json", optional: false);

        // Two HTTP/1.1 ports: REST + WebSocket on one, SOAP on its own internal port.
        var httpPort = config.GetValue("HTTP_PORT", 8080);
        var soapPort = config.GetValue("SOAP_PORT", 8081);
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.ListenAnyIP(httpPort, o => o.Protocols = HttpProtocols.Http1);
            k.ListenAnyIP(soapPort, o => o.Protocols = HttpProtocols.Http1);
        });

        AddSecurity(builder.Services, config["JWT_KEY"]);
        AddRest(builder.Services);
        builder.Services.AddServiceModelServices().AddServiceModelMetadata();
        // The WSDL shows the address the client really used (for example the port-forward address).
        builder.Services.AddSingleton<IServiceBehavior, UseRequestHeadersForMetadataAddressBehavior>();
        builder.Services.AddTransient<SeatAvailabilitySoap>();

        // Typed client generated from protos/seats.proto. The address is given at runtime.
        builder.Services.AddGrpcClient<Seats.V1.Seats.SeatsClient>(o =>
            o.Address = new Uri(config["SEATS_SERVICE_URL"] ?? "http://localhost:5001"))
            // Give up on one connection attempt after a second. Without this limit an attempt that started while
            // the Seats pod was gone can hang for minutes, and every request fails until it ends.
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(1) })
            // After a failure try to reconnect every half second (the default wait grows up to 2 minutes).
            .ConfigureChannel(o =>
            {
                o.InitialReconnectBackoff = TimeSpan.FromMilliseconds(500);
                o.MaxReconnectBackoff = TimeSpan.FromMilliseconds(500);
            });
        builder.Services.AddSingleton<SeatEvents>();
        builder.Services.AddSingleton<EnrolmentManager>();

        var app = builder.Build();
        app.UseExceptionHandler(e => e.Run(WriteError));

        // SOAP answers only on the SOAP port, everything else only on the main port.
        app.Use((context, next) =>
        {
            var isSoapPath = context.Request.Path.StartsWithSegments("/soap");
            if (isSoapPath == (context.Connection.LocalPort == soapPort))
                return next(context);
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        });

        app.UseSwagger();
        app.UseSwaggerUI();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapControllers();
        app.Map("/ws/seats", (HttpContext context, SeatEvents events, EnrolmentManager manager) => events.Handle(context, manager))
            .RequireAuthorization(); // no valid token: the handshake gets 401
        app.MapGet("/health", () => "ok").ExcludeFromDescription();

        ((IApplicationBuilder)app).UseServiceModel(soap =>
        {
            soap.AddService<SeatAvailabilitySoap>();
            // BasicHttpBinding = SOAP 1.1
            soap.AddServiceEndpoint<SeatAvailabilitySoap, ISeatAvailability>(new BasicHttpBinding(), "/soap/availability");
        });
        app.Services.GetRequiredService<ServiceMetadataBehavior>().HttpGetEnabled = true;
        return app;
    }

    private static void AddSecurity(IServiceCollection services, string? key)
    {
        if (key is null || key.Length < 32)
            throw new InvalidOperationException("Set JWT_KEY (at least 32 characters). See README: scripts/new-secret.sh.");

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
        {
            o.MapInboundClaims = false; // keep the claim names exactly as they are in the token
            o.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ValidateLifetime = true,
                RequireExpirationTime = true,
                ClockSkew = TimeSpan.Zero, // expired means expired, no extra 5 minutes
                ValidateIssuer = true,
                ValidIssuer = Issuer,
                ValidateAudience = true,
                ValidAudience = Audience,
                RoleClaimType = "role"
            };
        });
        services.AddAuthorization();
    }

    private static void AddRest(IServiceCollection services)
    {
        services.AddControllers()
            .AddApplicationPart(typeof(EnrolmentApp).Assembly) // so the controllers are also found when a test starts the app
            .ConfigureApiBehaviorOptions(o =>
            o.InvalidModelStateResponseFactory = context =>
            {
                var messages = context.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage);
                return new BadRequestObjectResult(new ErrorResponse { Code = "INVALID_REQUEST", Message = string.Join(" ", messages) });
            });

        services.AddSwaggerGen(o =>
        {
            o.SwaggerDoc("v1", new OpenApiInfo { Title = "SCM-4164 Enrolment API", Version = "v1" });
            o.IncludeXmlComments(Path.Combine(AppContext.BaseDirectory, "EnrolmentService.xml"));
            o.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT",
                Description = "Token from scripts/token.sh"
            });
            o.AddSecurityRequirement(document => new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference("Bearer", document)] = []
            });
        });
    }

    private static Task WriteError(HttpContext context)
    {
        var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
        var (status, code, message) = error is ApiException e
            ? (e.Status, e.Code, e.Message)
            : (500, "INTERNAL_ERROR", "Unexpected error.");
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(new ErrorResponse { Code = code, Message = message });
    }
}
