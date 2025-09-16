using Microsoft.AspNetCore.Mvc;
using Proxy.Brokers;
using Proxy.Collapse;
using Proxy.Utils;
using System.Text;

namespace Proxy.Controllers
{
    [Route("broker/{**path}")]
    [ApiController]
    public class BrokerController : ControllerBase
    {
        private readonly IBrokerClient _broker;
        private readonly RequestCollapser _collapser;

        public BrokerController(IBrokerClient broker, RequestCollapser collapser)
        {
            _broker = broker;
            _collapser = collapser;
        }

        [HttpGet, HttpPost]
        public async Task<IActionResult> Handle()
        {
            var fullPath = HttpContext.Request.Path + HttpContext.Request.QueryString;
            var method = HttpContext.Request.Method;

            using var reader = new StreamReader(HttpContext.Request.Body);
            var body = await reader.ReadToEndAsync();
            var payload = Encoding.UTF8.GetBytes(body);

            var fileKey = HashUtils.ComputeMd5(method + fullPath);

            try
            {
                var (status, responseBody) = await _collapser.HandleRequestAsync(
                    HttpContext.Request, fileKey, payload, _broker, TimeSpan.FromSeconds(60), HttpContext.RequestAborted);

                return StatusCode(status, responseBody);
            }
            catch (TimeoutException)
            {
                return StatusCode(StatusCodes.Status504GatewayTimeout, "timeout");
            }
        }
    }
}
