using RabbitMQ.Client;
using System.Text;
using System.Text.Json;

namespace SmartStorage.MessageBus
{
    /// <summary>
    /// Publica na fila de cada tipo de mensagem. Fica no MessageBus, e não num serviço, porque a
    /// API core e a AuthenticationAPI publicam; as credenciais chegam prontas, para este projeto
    /// não depender da configuração dos serviços.
    /// </summary>
    public class RabbitMQMessageSender : IRabbitMQMessageSender
    {
        private readonly string _hostName;
        private readonly string _password;
        private readonly string _userName;

        public RabbitMQMessageSender(string hostName, string userName, string password)
        {
            _hostName = hostName;
            _userName = userName;
            _password = password;
        }

        public void SendMessage(BaseMessage message, string queueName)
        {
            var factory = new ConnectionFactory
            {
                HostName = _hostName,
                UserName = _userName,
                Password = _password
            };

            using var connection = factory.CreateConnection();
            using var channel = connection.CreateModel();
            channel.QueueDeclare(queue: queueName, false, false, false, arguments: null);
            channel.BasicPublish(
                exchange: "", routingKey: queueName, basicProperties: null, body: Serialize(message));
        }

        // Pelo tipo de verdade da mensagem, e não pelo BaseMessage, senão só Id e
        // MessageCreated iriam no corpo.
        public static byte[] Serialize(BaseMessage message)
        {
            var options = new JsonSerializerOptions
            {
                WriteIndented = true,
            };
            var json = JsonSerializer.Serialize(message, message.GetType(), options);
            return Encoding.UTF8.GetBytes(json);
        }
    }
}
