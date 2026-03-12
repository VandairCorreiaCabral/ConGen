using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.OpenApi.Models;
using Yarp.ReverseProxy;

internal class Program
{
    private static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // 🔐 Configuração de autenticação JWT
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = builder.Configuration["Jwt:Issuer"],
                    ValidAudience = builder.Configuration["Jwt:Audience"],
                    IssuerSigningKey = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(
                        System.Text.Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"]!))
                };
            });

        // HttpClientFactory (usado pelo proxy)
        builder.Services.AddHttpClient("proxyClient")
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AllowAutoRedirect = false
            });

        // 🔄 Configuração do YARP (Reverse Proxy)
        builder.Services.AddReverseProxy()
            .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

        // 📑 Configuração do Swagger
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(options =>
        {
            // Documento principal com nome "v1"
            options.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "ConGen API Gateway",
                Version = "v1",
                Description = "Gateway que agrega os microserviços"
            });

            options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Name = "Authorization",
                Type = SecuritySchemeType.ApiKey,
                Scheme = "Bearer",
                BearerFormat = "JWT",
                In = ParameterLocation.Header
            });

            options.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            new string[] {}
        }
            });
        });

        var app = builder.Build();

        app.UseAuthentication();
        app.UseAuthorization();

        // Swagger UI do Gateway (na raiz)
        app.UseSwagger();
        app.UseSwaggerUI(c =>
        {
            // Documento principal do Gateway
            c.SwaggerEndpoint("/swagger/v1/swagger.json", "ConGen API Gateway v1");

            // Documentos dos microserviços via Gateway
            c.SwaggerEndpoint("/identity/swagger/v1/swagger.json", "Identity API");
            c.SwaggerEndpoint("/breeding/swagger/v1/swagger.json", "Breeding API");
            c.SwaggerEndpoint("/users/swagger/v1/swagger.json", "Users API");
            c.SwaggerEndpoint("/cryotanks/swagger/v1/swagger.json", "Cryotanks API");

            c.RoutePrefix = string.Empty; // UI na raiz http://localhost:5000/
        });

        // Ping de saúde
        app.MapGet("/ping", () => Results.Ok("API Gateway rodando 🚀"));

        // --- Proxy config models (leitura direta de IConfiguration) ---
        var proxySection = builder.Configuration.GetSection("ReverseProxy");
        var routeSections = proxySection.GetSection("Routes").GetChildren();
        var clusterSections = proxySection.GetSection("Clusters").GetChildren();

        // Construir rotas e clusters em memória
        var routes = new List<(string RouteId, string ClusterId, string MatchPathPrefix)>();
        foreach (var r in routeSections)
        {
            var clusterId = r.GetValue<string>("ClusterId") ?? throw new InvalidOperationException("Route sem ClusterId");
            var matchPath = r.GetSection("Match").GetValue<string>("Path") ?? throw new InvalidOperationException("Route sem Match.Path");
            // Converter "/identity/{**catch-all}" -> "/identity"
            var prefix = matchPath;
            var wildcard = "{**catch-all}";
            if (prefix.EndsWith("/" + wildcard)) prefix = prefix.Substring(0, prefix.Length - ("/" + wildcard).Length);
            if (prefix.EndsWith(wildcard)) prefix = prefix.Substring(0, prefix.Length - wildcard.Length);
            routes.Add((r.Key, clusterId, NormalizePrefix(prefix)));
        }
        // Ordenar por prefixo mais longo primeiro (evita colisões)
        routes = routes.OrderByDescending(x => x.MatchPathPrefix.Length).ToList();

        // Clusters: clusterId -> list of destinations (string addresses)
        var clusters = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in clusterSections)
        {
            var clusterId = c.Key;
            // Extrai o endereço corretamente, tratando formatos diferentes e garantindo List<string> (sem nulos)
            var dests = c.GetSection("Destinations").GetChildren()
                .Select(d => d.GetValue<string>("Address") ?? d.Value) // se Address for nulo, usa o Value
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(a => a!) // já filtrado; afirmar não-nulo para satisfazer nullability
                .ToList();

            // fallback: read nested "Destinations": { "destName": { "Address": "..." } }
            if (!dests.Any())
            {
                dests = c.GetSection("Destinations").GetChildren()
                    .SelectMany(d => d.GetChildren().Where(x => x.Key == "Address").Select(x => x.Value))
                    .Where(a => !string.IsNullOrWhiteSpace(a))
                    .Select(a => a!)
                    .ToList();
            }
            clusters[clusterId] = dests;
        }

        // Balancers: clusterId -> counter (round-robin)
        var counters = new ConcurrentDictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // Middleware de proxy simples com round-robin
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path.Value ?? "/";
            // Tentar encontrar rota correspondente por prefixo
            var match = routes.FirstOrDefault(r => PathStartsWith(path, r.MatchPathPrefix));
            if (match == default)
            {
                await next();
                return;
            }

            if (!clusters.TryGetValue(match.ClusterId, out var destinations) || destinations.Count == 0)
            {
                context.Response.StatusCode = (int)HttpStatusCode.BadGateway;
                await context.Response.WriteAsync($"Cluster '{match.ClusterId}' sem destinos configurados.");
                return;
            }

            // Round-robin index
            var idx = counters.AddOrUpdate(match.ClusterId, 0, (_, current) => (current + 1) % destinations.Count);
            var destination = destinations[idx];

            // Construir path para envio ao destino: remover prefixo
            var prefix = match.MatchPathPrefix;
            var forwardedPath = path;
            if (!string.IsNullOrEmpty(prefix) && prefix != "/")
            {
                if (forwardedPath.Length >= prefix.Length && forwardedPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    forwardedPath = forwardedPath.Substring(prefix.Length);
            }
            if (!forwardedPath.StartsWith("/")) forwardedPath = "/" + forwardedPath;

            // Construir URL final
            var baseAddress = destination;
            if (!baseAddress.EndsWith("/")) baseAddress += "/";
            var targetUri = new Uri(new Uri(baseAddress), forwardedPath.TrimStart('/'));
            var queryString = context.Request.QueryString.HasValue ? context.Request.QueryString.Value : string.Empty;
            var finalUri = new Uri(targetUri + queryString);

            var client = context.RequestServices.GetRequiredService<IHttpClientFactory>().CreateClient("proxyClient");

            // Criar request
            using var proxiedRequest = new HttpRequestMessage(new HttpMethod(context.Request.Method), finalUri);

            // Copy request headers
            foreach (var header in context.Request.Headers)
            {
                // Alguns headers são proibidos em HttpRequestMessage.Headers (Content headers) — lidamos com eles depois
                if (!proxiedRequest.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray()))
                {
                    // tentaremos adicionar aos content headers quando houver conteúdo
                }
            }

            // Copiar corpo se houver
            if (context.Request.ContentLength > 0 || context.Request.Body.CanRead)
            {
                proxiedRequest.Content = new StreamContent(context.Request.Body);
                if (context.Request.ContentType != null)
                    proxiedRequest.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(context.Request.ContentType);
            }

            // Enviar requisição
            HttpResponseMessage proxiedResponse;
            try
            {
                proxiedResponse = await client.SendAsync(proxiedRequest, HttpCompletionOption.ResponseHeadersRead, context.RequestAborted);
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                context.Response.StatusCode = 499;
                return;
            }
            catch (Exception ex)
            {
                context.Response.StatusCode = (int)HttpStatusCode.BadGateway;
                await context.Response.WriteAsync($"Erro ao encaminhar para {destination}: {ex.Message}");
                return;
            }

            // Copiar status code
            context.Response.StatusCode = (int)proxiedResponse.StatusCode;

            // Copiar headers de resposta
            foreach (var header in proxiedResponse.Headers)
            {
                context.Response.Headers[header.Key] = header.Value.ToArray();
            }
            foreach (var header in proxiedResponse.Content.Headers)
            {
                context.Response.Headers[header.Key] = header.Value.ToArray();
            }
            // Alguns headers não podem ser duplicados
            context.Response.Headers.Remove("transfer-encoding");

            // Copiar body
            await proxiedResponse.Content.CopyToAsync(context.Response.Body);
        });

        // Inicia a aplicação
        app.Run();

        static bool PathStartsWith(string path, string prefix)
        {
            if (string.IsNullOrEmpty(prefix) || prefix == "/") return true;
            if (!prefix.StartsWith("/")) prefix = "/" + prefix;
            if (!path.StartsWith("/")) path = "/" + path;
            // comparar segment-wise para evitar parcial match (ex: /user não bater com /users)
            if (path.Equals(prefix, StringComparison.OrdinalIgnoreCase)) return true;
            if (path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static string NormalizePrefix(string p)
        {
            if (string.IsNullOrEmpty(p)) return "/";
            if (!p.StartsWith("/")) p = "/" + p;
            if (p.EndsWith("/")) p = p.TrimEnd('/');
            return p == string.Empty ? "/" : p;
        }
    }   
}