using Calc.Silo;
using Demo.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);
var config = builder.Configuration.GetSection("Silo").Get<SiloConfig>() ?? new SiloConfig();
builder.UseOrleans(silo => silo.ConfigureCalcSilo(config));
await builder.Build().RunAsync();
