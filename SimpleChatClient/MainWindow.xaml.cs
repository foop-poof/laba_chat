using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace SimpleChatClient
{
    public class ChatMessage
    {
        public string Type { get; set; } = "message";
        public string From { get; set; } = "";
        public string To { get; set; } = "";
        public string Content { get; set; } = "";
        public byte[]? FileData { get; set; }
        public string FileName { get; set; } = "";
    }

    public partial class MainWindow : Window
    {
        private TcpClient? _client;
        private NetworkStream? _stream;
        private string _userName = "";
        private string _selectedUser = "";
        private bool _connected = false;

        public MainWindow()
        {
            InitializeComponent();
            lstUsers.SelectionChanged += Users_SelectionChanged;
            lstUsers.MouseDoubleClick += Users_MouseDoubleClick;
        }

        private async void Connect_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtName.Text))
            {
                MessageBox.Show("Введите имя пользователя");
                return;
            }

            _userName = txtName.Text.Trim();

            try
            {
                _client = new TcpClient();
                await _client.ConnectAsync(txtIP.Text, int.Parse(txtPort.Text));
                _stream = _client.GetStream();

                byte[] nameData = Encoding.UTF8.GetBytes(_userName);
                await _stream.WriteAsync(nameData, 0, nameData.Length);

                _connected = true;
                btnConnect.IsEnabled = false;
                btnDisconnect.IsEnabled = true;
                btnSend.IsEnabled = true;
                btnFile.IsEnabled = true;
                txtStatus.Text = "Подключен";
                txtStatus.Foreground = Brushes.Green;

                _ = Task.Run(ReceiveMessages);
                AddMessage($"[{DateTime.Now:HH:mm:ss}] Вы подключены как {_userName}");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка: {ex.Message}");
            }
        }

        private void Disconnect_Click(object sender, RoutedEventArgs e)
        {
            Disconnect();
        }

        private void Disconnect()
        {
            _connected = false;
            _stream?.Close();
            _client?.Close();

            btnConnect.IsEnabled = true;
            btnDisconnect.IsEnabled = false;
            btnSend.IsEnabled = false;
            btnFile.IsEnabled = false;
            txtStatus.Text = "Не подключен";
            txtStatus.Foreground = Brushes.Red;

            AddMessage($"[{DateTime.Now:HH:mm:ss}] Вы отключены");
        }

        private async Task ReceiveMessages()
        {
            byte[] buffer = new byte[1024 * 1024 * 10];

            while (_connected && _client != null && _client.Connected)
            {
                try
                {
                    int bytesRead = await _stream!.ReadAsync(buffer, 0, buffer.Length);
                    if (bytesRead == 0) break;

                    string json = Encoding.UTF8.GetString(buffer, 0, bytesRead);
                    var msg = JsonSerializer.Deserialize<ChatMessage>(json);

                    if (msg != null)
                    {
                        Dispatcher.Invoke(() =>
                        {
                            switch (msg.Type)
                            {
                                case "message":
                                    AddMessage($"[{DateTime.Now:HH:mm:ss}] {msg.From}: {msg.Content}");
                                    break;
                                case "private":
                                    AddMessage($"[{DateTime.Now:HH:mm:ss}] [Лично] {msg.From}: {msg.Content}");
                                    break;
                                case "status":
                                    AddMessage($"[{DateTime.Now:HH:mm:ss}] *** {msg.Content} ***");
                                    break;
                                case "file":
                                    if (msg.FileData != null && msg.FileData.Length > 0)
                                    {
                                        SaveFile(msg.FileName, msg.FileData);
                                        AddMessage($"[{DateTime.Now:HH:mm:ss}] {msg.From} отправил файл: {msg.FileName}");
                                    }
                                    break;
                                case "userlist":
                                    UpdateUserList(json);
                                    break;
                            }
                        });
                    }
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(() => AddMessage($"[Ошибка] {ex.Message}"));
                    Dispatcher.Invoke(() => Disconnect());
                    break;
                }
            }
        }

        private void UpdateUserList(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var users = doc.RootElement.GetProperty("Users").EnumerateArray();
                
                lstUsers.Items.Clear();
                lstUsers.Items.Add("Всем");
                
                foreach (var user in users)
                {
                    string name = user.GetString() ?? "";
                    if (name != _userName && !string.IsNullOrEmpty(name))
                    {
                        lstUsers.Items.Add(name);
                    }
                }
            }
            catch { }
        }

        private async void Send_Click(object sender, RoutedEventArgs e)
        {
            await SendMessage();
        }

        private void Message_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                _ = SendMessage();
            }
        }

        private async Task SendMessage()
        {
            if (string.IsNullOrWhiteSpace(txtMessage.Text)) return;

            var msg = new ChatMessage
            {
                Type = (_selectedUser == "Всем" || string.IsNullOrEmpty(_selectedUser)) ? "message" : "private",
                From = _userName,
                To = (_selectedUser == "Всем" || string.IsNullOrEmpty(_selectedUser)) ? "" : _selectedUser,
                Content = txtMessage.Text.Trim()
            };

            string json = JsonSerializer.Serialize(msg);
            byte[] data = Encoding.UTF8.GetBytes(json);

            try
            {
                await _stream!.WriteAsync(data, 0, data.Length);
                
                string target = string.IsNullOrEmpty(msg.To) ? "всем" : msg.To;
                AddMessage($"[{DateTime.Now:HH:mm:ss}] Вы -> {target}: {txtMessage.Text}");
                txtMessage.Clear();
            }
            catch (Exception ex)
            {
                AddMessage($"[Ошибка] {ex.Message}");
            }
        }

        private async void File_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog();
            dialog.Title = "Выберите файл";

            if (dialog.ShowDialog() == true)
            {
                try
                {
                    byte[] fileData = File.ReadAllBytes(dialog.FileName);
                    string fileName = Path.GetFileName(dialog.FileName);

                    Dispatcher.Invoke(() => progressFile.Visibility = Visibility.Visible);

                    var msg = new ChatMessage
                    {
                        Type = "file",
                        From = _userName,
                        To = (_selectedUser == "Всем" || string.IsNullOrEmpty(_selectedUser)) ? "" : _selectedUser,
                        FileName = fileName,
                        FileData = fileData,
                        Content = $"Файл: {fileName}"
                    };

                    string json = JsonSerializer.Serialize(msg);
                    byte[] data = Encoding.UTF8.GetBytes(json);

                    await _stream!.WriteAsync(data, 0, data.Length);

                    Dispatcher.Invoke(() => progressFile.Visibility = Visibility.Collapsed);
                    AddMessage($"[{DateTime.Now:HH:mm:ss}] Вы отправили файл: {fileName}");
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(() => progressFile.Visibility = Visibility.Collapsed);
                    MessageBox.Show($"Ошибка: {ex.Message}");
                }
            }
        }

        private void SaveFile(string fileName, byte[] data)
        {
            Dispatcher.Invoke(() =>
            {
                var dialog = new SaveFileDialog();
                dialog.FileName = fileName;

                if (dialog.ShowDialog() == true)
                {
                    File.WriteAllBytes(dialog.FileName, data);
                    MessageBox.Show($"Файл сохранён: {dialog.FileName}", "Файл получен");
                }
            });
        }

        private void AddMessage(string message)
        {
            var textBlock = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(5, 2, 5, 2)
            };
            
            lstMessages.Items.Add(textBlock);
            lstMessages.ScrollIntoView(textBlock);
        }

        private void Users_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (lstUsers.SelectedItem != null)
            {
                _selectedUser = lstUsers.SelectedItem.ToString() ?? "Всем";
                Title = $"Чат Клиент - отправка: {_selectedUser}";
            }
        }

        private void Users_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (lstUsers.SelectedItem != null)
            {
                _selectedUser = lstUsers.SelectedItem.ToString() ?? "Всем";
                Title = $"Чат Клиент - личное сообщение для: {_selectedUser}";
                txtMessage.Focus();
            }
        }
    }
}