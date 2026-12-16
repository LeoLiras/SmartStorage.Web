using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartStorage.Shared.Validation;
using SmartStorage_API.Hypermedia.Filters;
using SmartStorage.MessageBus;
using SmartStorage_API.Service;
using SmartStorage_Shared.VO;

namespace SmartStorage_API.Controllers
{
    [ApiVersion($"{Utils.apiVersion}")]
    [Route("api/storage/[controller]/v{version:apiVersion}")]
    [ApiController]
    [Authorize]
    public class ProductsController : ControllerBase
    {
        #region Propriedades

        private IProductBusiness _productService;
        private IAlertRecipientBusiness _alertRecipientBusiness;
        private IRabbitMQMessageSender _rabbitMQMessageSender;
        private ILogger<ProductsController> _logger;

        #endregion

        #region Construtores

        public ProductsController(
            IProductBusiness productService,
            IAlertRecipientBusiness alertRecipientBusiness,
            IRabbitMQMessageSender rabbitMQMessageSender,
            ILogger<ProductsController> logger)
        {
            _productService = productService;
            _alertRecipientBusiness = alertRecipientBusiness;
            _rabbitMQMessageSender = rabbitMQMessageSender;
            _logger = logger;
        }

        #endregion

        #region Métodos

        [HttpGet]
        [TypeFilter(typeof(HyperMediaFilter))]
        public IActionResult FindAllProducts([FromQuery] int? page, [FromQuery] int pageSize = 10, [FromQuery] string search = null)
        {
            if (page is null)
                return Ok(_productService.FindAllProducts());

            var (items, total) = _productService.FindProductsPage(page.Value, pageSize, search);

            Response.Headers[Pagination.TotalCountHeader] = total.ToString();

            return Ok(items);
        }

        [HttpGet("{id}")]
        [TypeFilter(typeof(HyperMediaFilter))]
        public IActionResult FindProductById(int id)
        {
            return Ok(_productService.FindProductById(id));
        }

        [HttpGet("by-code/{code}")]
        [TypeFilter(typeof(HyperMediaFilter))]
        public IActionResult FindProductByCode(string code)
        {
            return Ok(_productService.FindProductByCode(code));
        }

        [HttpPost]
        [TypeFilter(typeof(HyperMediaFilter))]
        public IActionResult CreateNewProduct([FromBody] ProductVO newProduct)
        {
            if (string.IsNullOrWhiteSpace(newProduct.Name))
                throw new BusinessException("O Nome do Produto é obrigatório.");

            var created = _productService.CreateNewProduct(newProduct);

            PublishNewProductAlert(newProduct, created.Id);

            return Ok(newProduct);
        }

        [HttpPut("{productId}")]
        [TypeFilter(typeof(HyperMediaFilter))]
        public IActionResult UpdateProduct(int productId, [FromBody] ProductVO product)
        {
            if (productId.Equals(0))
                throw new BusinessException("O campo ID do Produto é obrigatório.");

            return Ok(_productService.UpdateProduct(productId, product));
        }

        [HttpPost("{productId}/adjust-stock")]
        [TypeFilter(typeof(HyperMediaFilter))]
        public IActionResult AdjustProductStock(int productId, [FromBody] StockAdjustmentVO adjustment)
        {
            if (productId.Equals(0))
                throw new BusinessException("O campo ID do Produto é obrigatório.");

            if (adjustment is null)
                throw new BusinessException("Os dados do ajuste são obrigatórios.");

            return Ok(_productService.AdjustProductStock(productId, adjustment.Quantity, adjustment.Reason));
        }

        private void PublishNewProductAlert(ProductVO product, int productId)
        {
            var recipients = _alertRecipientBusiness.FindAlertRecipients();

            // Sem destinatário, o envio falharia na EmailAPI e a mensagem ficaria parada na fila.
            if (recipients.Count == 0)
            {
                _logger.LogWarning("Aviso de produto novo não publicado para o produto {ProductId}: a empresa não tem administrador ativo com e-mail confirmado.", productId);
                return;
            }

            _rabbitMQMessageSender.SendMessage(new NewProductAlertVO
            {
                Name = product.Name,
                Descricao = product.Descricao,
                Qntd = product.Qntd,
                Recipients = recipients,
            }, NewProductAlertVO.QueueName);
        }

        #endregion
    }
}
