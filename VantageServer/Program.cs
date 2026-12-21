using GraphQL.Execution;
using VantageInterface;
using VantageServer;

var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<List<HouseConfiguration>>(builder.Configuration.GetSection("Houses"));
builder.Services.AddGraphQL(b => b
    .AddSystemTextJson()
    .AddAutoSchema<Query>()
    .AddExecutionStrategy<SerialExecutionStrategy>(GraphQLParser.AST.OperationType.Query));
builder.Services.AddSingleton<VConnectionManager>();
builder.Services.AddSingleton<HouseManager>();

var app = builder.Build();

app.UseGraphQL();
app.UseGraphQLPlayground("/", new GraphQL.Server.Ui.Playground.PlaygroundOptions { SchemaPollingEnabled = false });

await app.RunAsync();
