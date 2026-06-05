using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace SimpleChatServer
{
    // Модели сообщений
    public class ChatMessage
    {
        public string Type { get; set; } = "message"; // message, file, private, status
        public string From { get; set; } = "";
        public string To { get; set; } = ""; // для личных сообщений
        public string Content { get; set; } = "";
        public byte[]? FileData { get; set; }
        public string FileName { get; set; } = "";
    }

    class ClientInfo
    {
        public TcpClient Client { get; set; }
        public string Name { get; set; }
        public NetworkStream Stream { get; set; }
    }

    class Program
    {
        static List<ClientInfo> _clients = new List<ClientInfo>();
        static readonly object _lock = new object();

        static async Task Main(string[] args)
        {
            Console.WriteLine("🚀 Чат-сервер запущен...");
            
            TcpListener listener = new TcpListener(IPAddress.Any, 8888);
            listener.Start();
            Console.WriteLine("Ожидание подключений на порту 8888...");

            while (true)
            {
                var client = await listener.AcceptTcpClientAsync();
                _ = Task.Run(() => HandleClient(client));
            }
        }

        static async Task HandleClient(TcpClient tcpClient)
        {
            string clientName = "";
            NetworkStream stream = tcpClient.GetStream();
            byte[] buffer = new byte[1024 * 1024 * 10]; // 10MB для файлов

            try
            {
                // Получаем имя пользователя при подключении
                int bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length);
                clientName = Encoding.UTF8.GetString(buffer, 0, bytesRead);
                
                lock (_lock)
                {
                    _clients.Add(new ClientInfo 
                    { 
                        Client = tcpClient, 
                        Name = clientName, 
                        Stream = stream 
                    });
                }
                
                Console.WriteLine($"✅ {clientName} подключился");
                await BroadcastStatus($"{clientName} вошёл в чат", "status");
                await UpdateUserList();

                // Обработка сообщений
                while (true)
                {
                    bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length);
                    if (bytesRead == 0) break;

                    string json = Encoding.UTF8.GetString(buffer, 0, bytesRead);
                    var message = JsonSerializer.Deserialize<ChatMessage>(json);
                    
                    if (message != null)
                    {
                        Console.WriteLine($"📩 От {message.From} -> {message.To ?? "всем"}: {message.Content}");
                        
                        if (message.Type == "file")
                        {
                            await HandleFileTransfer(message);
                        }
                        else if (message.Type == "private" && !string.IsNullOrEmpty(message.To))
                        {
                            await SendPrivateMessage(message);
                        }
                        else
                        {
                            await BroadcastMessage(message);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка: {ex.Message}");
            }
            finally
            {
                lock (_lock)
                {
                    var client = _clients.FirstOrDefault(c => c.Name == clientName);
                    if (client != null)
                    {
                        _clients.Remove(client);
                        client.Client.Close();
                    }
                }
                
                Console.WriteLine($"❌ {clientName} отключился");
                await BroadcastStatus($"{clientName} покинул чат", "status");
                await UpdateUserList();
            }
        }

        static async Task BroadcastMessage(ChatMessage message)
        {
            string json = JsonSerializer.Serialize(message);
            byte[] data = Encoding.UTF8.GetBytes(json);
            
            lock (_lock)
            {
                foreach (var client in _clients)
                {
                    try
                    {
                        client.Stream.Write(data, 0, data.Length);
                    }
                    catch { }
                }
            }
            await Task.CompletedTask;
        }

        static async Task SendPrivateMessage(ChatMessage message)
        {
            string json = JsonSerializer.Serialize(message);
            byte[] data = Encoding.UTF8.GetBytes(json);
            
            lock (_lock)
            {
                var target = _clients.FirstOrDefault(c => c.Name == message.To);
                var sender = _clients.FirstOrDefault(c => c.Name == message.From);
                
                if (target != null)
                {
                    try
                    {
                        target.Stream.Write(data, 0, data.Length);
                    }
                    catch { }
                }
                
                if (sender != null && sender.Name != message.To)
                {
                    try
                    {
                        sender.Stream.Write(data, 0, data.Length);
                    }
                    catch { }
                }
            }
            await Task.CompletedTask;
        }

        static async Task HandleFileTransfer(ChatMessage message)
        {
            if (string.IsNullOrEmpty(message.To))
            {
                await BroadcastMessage(message);
            }
            else
            {
                await SendPrivateMessage(message);
            }
        }

        static async Task BroadcastStatus(string status, string type)
        {
            var msg = new ChatMessage { Type = type, Content = status };
            await BroadcastMessage(msg);
        }

        static async Task UpdateUserList()
        {
            var userList = new List<string>();
            lock (_lock)
            {
                userList = _clients.Select(c => c.Name).ToList();
            }
            
            string json = JsonSerializer.Serialize(new 
            { 
                Type = "userlist", 
                Users = userList 
            });
            
            byte[] data = Encoding.UTF8.GetBytes(json);
            
            lock (_lock)
            {
                foreach (var client in _clients)
                {
                    try
                    {
                        client.Stream.Write(data, 0, data.Length);
                    }
                    catch { }
                }
            }
        }
    }
}