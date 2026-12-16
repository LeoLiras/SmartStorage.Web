using SmartStorage.Shared.Enum;
using SmartStorage.Shared.Validation;
using SmartStorage_API.Data.Converter.Implementations;
using SmartStorage_API.Model.Context;
using SmartStorage_API.Repository.Interfaces;
using SmartStorage_API.Service.Nfe;
using SmartStorage_Shared.Model;
using SmartStorage_Shared.VO;

namespace SmartStorage_API.Service.Implementations
{
    public class ProductBusinessImplementation : IProductBusiness
    {
        #region Propriedades

        private readonly SmartStorageContext _context;

        private readonly ProductConverter _converter;

        private readonly IProductStockMovementRepository _movementRepository;

        private readonly IStockAlertBusiness _stockAlert;

        #endregion

        #region Construtores

        public ProductBusinessImplementation(SmartStorageContext context, IProductStockMovementRepository movementRepository, IStockAlertBusiness stockAlert)
        {
            _context = context;
            _converter = new ProductConverter(_context);
            _movementRepository = movementRepository;
            _stockAlert = stockAlert;
        }

        #endregion

        #region Métodos

        public List<ProductVO> FindAllProducts()
        {
            return _converter.Parse(_context.Products.OrderBy(q => q.ProName).ToList());
        }

        public (List<ProductVO> Items, int Total) FindProductsPage(int page, int pageSize, string search)
        {
            if (page < 1)
                throw new BusinessException("A página deve ser maior que zero.");

            if (pageSize < 1 || pageSize > Pagination.MaxPageSize)
                throw new BusinessException($"O tamanho da página deve estar entre 1 e {Pagination.MaxPageSize}.");

            var query = _context.Products.AsQueryable();

            if (!string.IsNullOrWhiteSpace(search))
                query = query.Where(p => p.ProName.Contains(search.Trim()));

            var total = query.Count();

            var products = query
                .OrderBy(p => p.ProName)
                .ThenBy(p => p.ProId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            return (_converter.Parse(products), total);
        }

        public ProductVO FindProductById(int id)
        {
            var product = _context.Products.SingleOrDefault(x => x.ProId.Equals(id));

            if (product is null)
                throw new BusinessException("Produto não encontrado com o ID informado");

            return _converter.Parse(product);
        }

        public ProductVO FindProductByCode(string code)
        {
            code = code.Trim();

            var product = _context.Products.SingleOrDefault(p => p.ProCodigo == code);

            if (product is null)
                throw new BusinessException("Produto não encontrado com o código informado.");

            return _converter.Parse(product);
        }

        public ProductVO CreateNewProduct(ProductVO product)
        {
            var productSearch = _context.Products.FirstOrDefault(x => x.ProName == product.Name);

            if (productSearch != null)
                throw new BusinessException("Produto já cadastrado.");

            var emplyeeSearch = _context.Employees.FirstOrDefault(x => x.EmpId == product.EmployeeId);

            if (emplyeeSearch == null)
                throw new BusinessException("Funcionario não encontrado com o ID informado.");

            if (product.Qntd < 0)
                throw new BusinessException("A quantidade do produto não pode ser negativa.");

            ValidateMinimumStock(product.MinimumStock);

            ValidateVolume(product.Volume);

            ValidateInitialPrice(product.PrecoInicial);

            ValidateImage(product.ProImage);

            var code = ValidateCode(product.Codigo, productId: 0);

            ValidateConversionFactor(product.FatorConversao);

            var newProduct = new Product
            {
                ProName = product.Name,
                ProDescription = product.Descricao,
                ProDateRegister = DateTime.UtcNow,
                ProQntd = 0,
                ProMinimumStock = product.MinimumStock,
                ProVolume = product.Volume,
                ProPrecoInicial = product.PrecoInicial,
                ProCodigo = code,
                ProFatorConversao = product.FatorConversao,
                ProEmpId = product.EmployeeId,
                ProImage = product.ProImage
            };

            _context.Add(newProduct);
            _context.SaveChanges();

            if (product.Qntd > 0)
                _movementRepository.CreateNewStockMovement(
                    newProduct.ProId,
                    shelfId: null,
                    TipoMovimentacao.Entrada,
                    product.Qntd);

            return _converter.Parse(newProduct);

        }

        public ProductVO UpdateProduct(int productId, ProductVO product)
        {
            var searchProduct = _context.Products.FirstOrDefault(x => x.ProId == productId);

            if (searchProduct == null)
                throw new BusinessException("Produto não encontrado com o ID informado.");

            var prod = _context.Products.FirstOrDefault(x => x.ProName == product.Name && x.ProId != productId);

            if (prod != null)
                throw new BusinessException("Já existe um produto cadastrado com esse nome.");

            var employee = _context.Employees.FirstOrDefault(x => x.EmpId == product.EmployeeId);

            if (employee == null)
                throw new BusinessException("Colaborador com o ID informado não encontrado.");

            ValidateMinimumStock(product.MinimumStock);

            ValidateVolume(product.Volume);

            ValidateInitialPrice(product.PrecoInicial);

            ValidateImage(product.ProImage);

            var code = ValidateCode(product.Codigo, productId);

            ValidateConversionFactor(product.FatorConversao);

            searchProduct.ProCodigo = code;

            searchProduct.ProFatorConversao = product.FatorConversao;

            searchProduct.ProEmpId = product.EmployeeId;

            searchProduct.ProMinimumStock = product.MinimumStock;

            searchProduct.ProVolume = product.Volume;

            searchProduct.ProPrecoInicial = product.PrecoInicial;

            if (!string.IsNullOrWhiteSpace(product.Name))
                searchProduct.ProName = product.Name;

            if (!string.IsNullOrWhiteSpace(product.Descricao))
                searchProduct.ProDescription = product.Descricao;

            searchProduct.ProImage = product.ProImage;

            if (product.StockAdjustment is null)
                _context.SaveChanges();
            else
            {
                var delta = CalculateStockAdjustmentDelta(searchProduct, product.StockAdjustment.Quantity);

                var totalBefore = _movementRepository.FindProductTotalBalance(productId);

                _movementRepository.CreateNewStockMovement(
                    productId,
                    shelfId: null,
                    TipoMovimentacao.Ajuste,
                    delta,
                    product.StockAdjustment.Reason);

                _stockAlert.NotifyIfBelowMinimum(productId, totalBefore, "Ajuste");
            }

            return _converter.Parse(searchProduct);
        }

        public ProductVO AdjustProductStock(int productId, int newQuantity, string reason)
        {
            var product = _context.Products.FirstOrDefault(x => x.ProId == productId);

            if (product is null)
                throw new BusinessException("Produto não encontrado com o ID informado.");

            var delta = CalculateStockAdjustmentDelta(product, newQuantity);

            var totalBefore = _movementRepository.FindProductTotalBalance(productId);

            _movementRepository.CreateNewStockMovement(
                productId,
                shelfId: null,
                TipoMovimentacao.Ajuste,
                delta,
                reason);

            _stockAlert.NotifyIfBelowMinimum(productId, totalBefore, "Ajuste");

            return _converter.Parse(product);
        }

        private string ValidateCode(string code, int productId)
        {
            if (string.IsNullOrWhiteSpace(code))
                return null;

            code = code.Trim();

            if (!NfeXmlReader.IsValidGtin(code))
                throw new BusinessException("O código de barras não é um GTIN válido: confira os dígitos.");

            var owner = _context.Products.FirstOrDefault(p => p.ProCodigo == code && p.ProId != productId);

            if (owner is not null)
                throw new BusinessException($"O código de barras {code} já pertence ao produto {owner.ProName}.");

            return code;
        }

        private static void ValidateConversionFactor(int factor)
        {
            if (factor < 1)
                throw new BusinessException("O fator de conversão deve ser maior que zero.");
        }

        private static void ValidateMinimumStock(int minimumStock)
        {
            if (minimumStock < 0)
                throw new BusinessException("O estoque mínimo não pode ser negativo.");
        }

        private static void ValidateImage(byte[] image)
        {
            var refusal = ProductImagePolicy.Validate(image);

            if (refusal is not null)
                throw new BusinessException(refusal);
        }

        private static void ValidateVolume(decimal? volume)
        {
            if (volume <= 0)
                throw new BusinessException("O volume do produto deve ser maior que zero.");
        }

        private static void ValidateInitialPrice(decimal? price)
        {
            if (price <= 0)
                throw new BusinessException("O preço inicial do produto deve ser maior que zero.");
        }

        private static int CalculateStockAdjustmentDelta(Product product, int newQuantity)
        {
            if (newQuantity < 0)
                throw new BusinessException("A quantidade do ajuste não pode ser negativa.");

            var quantityDelta = newQuantity - product.ProQntd;

            if (quantityDelta == 0)
                throw new BusinessException("A quantidade informada é igual ao saldo atual do depósito.");

            return quantityDelta;
        }

        #endregion
    }
}
