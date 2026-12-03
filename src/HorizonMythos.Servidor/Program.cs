using HorizonMythos.Servidor.Api;
using HorizonMythos.Servidor.Api.Cuentas;
using HorizonMythos.Servidor.Hubs;
using HorizonMythos.Servidor.Persistencia;
using HorizonMythos.Servidor.Servicios;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Npgsql;

var constructor = WebApplication.CreateBuilder(args);
string? puertoRender = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(puertoRender))
    constructor.Configuration["Kestrel:Endpoints:Http:Url"] = $"http://0.0.0.0:{puertoRender}";
IConfiguration configuracion = constructor.Configuration;

string cadenaConexion = configuracion.GetConnectionString("Principal") ?? "";
string cadenaEfectiva = string.IsNullOrWhiteSpace(cadenaConexion)
    ? "Host=localhost;Database=horizon_mythos"
    : cadenaConexion;
cadenaEfectiva = NormalizarCadenaConexion(cadenaEfectiva);

constructor.Services.AddDbContext<ContextoBd>(opciones => opciones.UseNpgsql(cadenaEfectiva));
constructor.Services.AddSignalR();
constructor.Services.Configure<OpcionesCombate>(configuracion.GetSection("Combate"));

constructor.Services.AddSingleton<CatalogoServicio>();
constructor.Services.AddSingleton<SalaCombateServicio>();
constructor.Services.AddSingleton<EmparejamientoServicio>();
constructor.Services.AddSingleton<PresenciaServicio>();
constructor.Services.AddScoped<ClasificacionServicio>();
constructor.Services.AddSingleton<IEnvioCorreo, EnvioCorreoSmtp>();

constructor.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(opciones =>
    {
        opciones.Cookie.Name = "hm_sesion";
        opciones.Cookie.HttpOnly = true;
        opciones.Cookie.SameSite = SameSiteMode.Lax;
        opciones.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        opciones.SlidingExpiration = true;
        opciones.Events.OnRedirectToLogin = contexto =>
        {
            contexto.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        opciones.Events.OnRedirectToAccessDenied = contexto =>
        {
            contexto.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    });
constructor.Services.AddAuthorization();

string[] origenes = configuracion.GetSection("Cors:Origenes").Get<string[]>() ?? Array.Empty<string>();
if (origenes.Length > 0)
{
    constructor.Services.AddCors(opciones => opciones.AddDefaultPolicy(politica =>
        politica.WithOrigins(origenes).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
}

var aplicacion = constructor.Build();

if (configuracion.GetValue("Persistencia:MigrarAutomaticamente", false))
{
    using IServiceScope ambito = aplicacion.Services.CreateScope();
    var bd = ambito.ServiceProvider.GetRequiredService<ContextoBd>();
    bd.Database.Migrate();
}

aplicacion.UseStaticFiles();
if (origenes.Length > 0) aplicacion.UseCors();
aplicacion.UseAuthentication();
aplicacion.UseAuthorization();

aplicacion.MapGet("/api/salud", (IConfiguration cfg) => Results.Ok(new
{
    estado = "ok",
    servicio = "HorizonMythos.Servidor",
    version = "4.6.0",
    persistencia = string.IsNullOrWhiteSpace(cfg.GetConnectionString("Principal"))
        ? "sin-configurar"
        : "configurada",
    utc = DateTimeOffset.UtcNow
}));

aplicacion.MapCatalogo();
aplicacion.MapCuentas();
aplicacion.MapEquipos();
aplicacion.MapRepeticiones();
aplicacion.MapGaleria();
aplicacion.MapRanking();
aplicacion.MapCombates();
aplicacion.MapHub<HubCombate>("/hub/combate");

aplicacion.Run();

static string NormalizarCadenaConexion(string cadena)
{
    if (!cadena.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) &&
        !cadena.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        return cadena;

    var uri = new Uri(cadena);
    string[] credenciales = uri.UserInfo.Split(':', 2);
    var constructor = new NpgsqlConnectionStringBuilder
    {
        Host = uri.Host,
        Port = uri.IsDefaultPort ? 5432 : uri.Port,
        Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
        Username = Uri.UnescapeDataString(credenciales[0]),
        Password = credenciales.Length > 1 ? Uri.UnescapeDataString(credenciales[1]) : ""
    };

    foreach (string parametro in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
    {
        string[] partes = parametro.Split('=', 2);
        if (partes.Length != 2) continue;
        if (!Uri.UnescapeDataString(partes[0]).Equals("sslmode", StringComparison.OrdinalIgnoreCase))
            continue;

        constructor.SslMode = Uri.UnescapeDataString(partes[1]).ToLowerInvariant() switch
        {
            "disable" => SslMode.Disable,
            "allow" => SslMode.Allow,
            "prefer" => SslMode.Prefer,
            "require" => SslMode.Require,
            "verify-ca" => SslMode.VerifyCA,
            "verify-full" => SslMode.VerifyFull,
            _ => constructor.SslMode
        };
    }

    return constructor.ConnectionString;
}

public partial class Program { }
