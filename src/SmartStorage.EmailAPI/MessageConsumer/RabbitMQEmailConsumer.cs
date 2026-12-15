using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using SmartStorage.Configurations.Config.RabbitMQ;
using SmartStorage.EmailAPI.Repository;
using SmartStorage.EmailAPI.Repository.Interfaces;
using SmartStorage_Shared.VO;
using System.Text;
using System.Text.Json;

namespace SmartStorage.EmailAPI.MessageConsumer
{
    public class RabbitMQEmailConsumer : BackgroundService
    {
        private readonly IEmailRepository _repository;
        private readonly RabbitMQSettings _settings;
        private readonly ILogger<RabbitMQEmailConsumer> _logger;
        private IConnection _connection;
        private IModel _channel;

        public RabbitMQEmailConsumer(IEmailRepository repository, RabbitMQSettings settings, ILogger<RabbitMQEmailConsumer> logger)
        {
            _repository = repository;
            _settings = settings;
            _logger = logger;

            var factory = new ConnectionFactory
            {
                HostName = _settings.HostName,
                UserName = _settings.UserName,
                Password = _settings.Password
            };

            _connection = factory.CreateConnection();
            _channel = _connection.CreateModel();
            _channel.QueueDeclare(queue: NewProductAlertVO.QueueName, false, false, false, arguments: null);
            _channel.QueueDeclare(queue: LowStockAlertVO.QueueName, false, false, false, arguments: null);
            _channel.QueueDeclare(queue: EmailConfirmationVO.QueueName, false, false, false, arguments: null);
            _channel.QueueDeclare(queue: PasswordResetVO.QueueName, false, false, false, arguments: null);
            _channel.QueueDeclare(queue: PasswordChangedVO.QueueName, false, false, false, arguments: null);
        }

        protected override Task ExecuteAsync(CancellationToken stoppingToken)
        {
            stoppingToken.ThrowIfCancellationRequested();
            var consumer = new EventingBasicConsumer(_channel);
            consumer.Received += (chanel, evt) =>
            {
                var content = Encoding.UTF8.GetString(evt.Body.ToArray());
                ProductVO vo = JsonSerializer.Deserialize<ProductVO>(content);
                ProcessOrder(vo).GetAwaiter().GetResult();
                _channel.BasicAck(evt.DeliveryTag, false);
            };
            _channel.BasicConsume(NewProductAlertVO.QueueName, false, consumer);

            var lowStockConsumer = new EventingBasicConsumer(_channel);
            lowStockConsumer.Received += (chanel, evt) =>
            {
                var content = Encoding.UTF8.GetString(evt.Body.ToArray());
                var alert = JsonSerializer.Deserialize<LowStockAlertVO>(content);

                try
                {
                    _repository.LowStockEmail(alert).GetAwaiter().GetResult();
                    _channel.BasicAck(evt.DeliveryTag, false);

                    _logger.LogInformation("E-mail de estoque mínimo enviado para o produto {ProductId}.", alert.ProductId);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Falha ao enviar o e-mail de estoque mínimo do produto {ProductId}.", alert.ProductId);
                }
            };
            _channel.BasicConsume(LowStockAlertVO.QueueName, false, lowStockConsumer);

            ConsumeUserEmail<EmailConfirmationVO>(EmailConfirmationVO.QueueName, _repository.EmailConfirmationEmail, "confirmação de e-mail");
            ConsumeUserEmail<PasswordResetVO>(PasswordResetVO.QueueName, _repository.PasswordResetEmail, "redefinição de senha");
            ConsumeUserEmail<PasswordChangedVO>(PasswordChangedVO.QueueName, _repository.PasswordChangedEmail, "senha alterada");

            return Task.CompletedTask;
        }

        // O log não leva o endereço nem o link: o link carrega o token, que nunca vai para log.
        private void ConsumeUserEmail<T>(string queueName, Func<T, Task> send, string description)
        {
            var consumer = new EventingBasicConsumer(_channel);
            consumer.Received += (chanel, evt) =>
            {
                try
                {
                    var message = JsonSerializer.Deserialize<T>(Encoding.UTF8.GetString(evt.Body.ToArray()));
                    send(message).GetAwaiter().GetResult();
                    _channel.BasicAck(evt.DeliveryTag, false);

                    _logger.LogInformation("E-mail de {Description} enviado.", description);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Falha ao enviar o e-mail de {Description}.", description);
                }
            };
            _channel.BasicConsume(queueName, false, consumer);
        }

        private async Task ProcessOrder(ProductVO vo)
        {
            await _repository.NewProductEmail(vo);
        }
    }
}
