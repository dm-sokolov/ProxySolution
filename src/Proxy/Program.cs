using Proxy.Brokers;
using Proxy.Collapse;

namespace Proxy
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);
            ConfigureServices(builder);

            var app = builder.Build();
            ConfigureMiddleware(app);

            app.Run();
        }

        private static void ConfigureServices(WebApplicationBuilder builder)
        {
            var brokerDir = builder.Configuration["Broker:File:Directory"] ?? "./broker";

            builder.Services.AddSingleton<IBrokerClient>(_ => new FileBrokerClient(brokerDir));
            builder.Services.AddSingleton<ICollapseKeyProvider, DefaultCollapseKeyProvider>();
            builder.Services.AddSingleton<RequestCollapser>();

            builder.Services.AddControllers();
            builder.Services.AddEndpointsApiExplorer();
            builder.Services.AddSwaggerGen();
        }

        private static void ConfigureMiddleware(WebApplication app)
        {
            if (app.Environment.IsDevelopment())
            {
                app.UseSwagger();
                app.UseSwaggerUI();
            }

            app.UseHttpsRedirection();
            app.UseAuthorization();
            app.MapControllers();
        }
    }
}
