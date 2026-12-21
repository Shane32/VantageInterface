using GraphQL;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace VantageApi;

public sealed class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        var authentication = builder.Configuration.GetSection("Authentication");

        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options => {
                options.Authority = authentication["Authority"];
                options.Audience = authentication["Audience"];
                options.MapInboundClaims = false;
            });
        builder.Services.AddAuthorization();
        builder.Services.AddGraphQL(graphQL => graphQL
            .AddAutoSchema<Query>()
            .AddSystemTextJson());

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseGraphQL("/graphql", options => {
            options.AuthorizationRequired = true;
            options.HandleWebSockets = false;
        });

        await app.RunAsync();
    }
}
