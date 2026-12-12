using Calc.Api;
using Calc.Contracts;
using Demo.Configuration;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration.GetSection("Client").Get<ClientConfig>() ?? new ClientConfig();

builder.Host.UseOrleansClient(client => client.ConfigureCalcClient(config));

var app = builder.Build();

app.MapGet("/whoami", () => new { api = Environment.MachineName });

var calc = app.MapGroup("/calc/{key}");
calc.MapPost("/push", ([FromRoute] string key, [FromBody] decimal value, IGrainFactory grains) =>
    CalcCalls.Run(() => grains.GetGrain<ICalculatorGrain>(key).Push(value)));
calc.MapPost("/pop", (string key, IGrainFactory grains) =>
    CalcCalls.Run(() => grains.GetGrain<ICalculatorGrain>(key).Pop()));
calc.MapGet("/peek", (string key, IGrainFactory grains) =>
    CalcCalls.Run(() => grains.GetGrain<ICalculatorGrain>(key).Peek()));
calc.MapPost("/add", (string key, IGrainFactory grains) =>
    CalcCalls.Run(() => grains.GetGrain<ICalculatorGrain>(key).Add()));
calc.MapPost("/sub", (string key, IGrainFactory grains) =>
    CalcCalls.Run(() => grains.GetGrain<ICalculatorGrain>(key).Sub()));
calc.MapPost("/mul", (string key, IGrainFactory grains) =>
    CalcCalls.Run(() => grains.GetGrain<ICalculatorGrain>(key).Mul()));
calc.MapPost("/div", (string key, IGrainFactory grains) =>
    CalcCalls.Run(() => grains.GetGrain<ICalculatorGrain>(key).Div()));
calc.MapPost("/copy/{otherKey}", (string key, string otherKey, IGrainFactory grains) =>
    CalcCalls.Run(() => grains.GetGrain<ICalculatorGrain>(key).Copy(otherKey)));
calc.MapGet("/events", (string key, IClusterClient client, HttpContext http, CancellationToken ct) =>
    CalcEvents.Stream(client, key, http.Response, ct));

app.Run();

/// <summary>Entry point marker for integration tests (both demo hosts use top-level <c>Program</c>).</summary>
public sealed class ApiMarker;
