using System.Collections.Concurrent;
using System.Text;

namespace Proxy.Brokers
{
    /// <summary>
    /// Реализация брокера сообщений через файловую систему.
    /// - Запросы сохраняются как *.req
    /// - Ответы брокера появляются как *.resp
    /// - Подписчики ожидают ответа через TaskCompletionSource
    /// </summary>
    public class FileBrokerClient : IBrokerClient
    {
        private readonly string _brokerDirectory;
        private readonly FileSystemWatcher _responseWatcher;

        private readonly ConcurrentDictionary<string, TaskCompletionSource<(int StatusCode, byte[] Body)>> _pendingRequests = new();

        public FileBrokerClient(string brokerDirectory)
        {
            _brokerDirectory = brokerDirectory ?? throw new ArgumentNullException(nameof(brokerDirectory));
            if (!Directory.Exists(_brokerDirectory))
                Directory.CreateDirectory(_brokerDirectory);

            _responseWatcher = new FileSystemWatcher(_brokerDirectory, "*.resp")
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite
            };
            _responseWatcher.Created += (_, e) => HandleResponseFile(e.FullPath);
            _responseWatcher.EnableRaisingEvents = true;
        }

        /// <summary>
        /// Отправляет запрос брокеру, создавая файл *.req.
        /// </summary>
        /// <param name="requestKey">Ключ запроса (имя файла без расширения).</param>
        /// <param name="payload">Содержимое запроса.</param>
        /// <param name="ct">Токен отмены.</param>
        public async Task<string> SendRequestAsync(string requestKey, byte[] payload, CancellationToken ct)
        {
            string tempFile = Path.Combine(_brokerDirectory, $"{requestKey}.req.tmp");
            string requestFile = Path.Combine(_brokerDirectory, $"{requestKey}.req");

            await File.WriteAllBytesAsync(tempFile, payload, ct);

            File.Move(tempFile, requestFile, overwrite: true);

            return requestKey;
        }

        /// <summary>
        /// Ожидает ответа от брокера по ключу, либо выбрасывает TimeoutException.
        /// </summary>
        public Task<(int StatusCode, byte[] Body)> WaitForResponseAsync(
            string requestKey,
            TimeSpan timeout,
            CancellationToken ct)
        {
            var tcs = new TaskCompletionSource<(int, byte[])>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            _pendingRequests[requestKey] = tcs;

            var responseFilePath = Path.Combine(_brokerDirectory, $"{requestKey}.resp");

            if (File.Exists(responseFilePath))
            {
                HandleResponseFile(responseFilePath);
            }

            _ = StartTimeoutTimerAsync(requestKey, timeout, tcs, ct);

            return tcs.Task;
        }

        /// <summary>
        /// Запускает асинхронный таймер, который по истечении времени
        /// отменяет ожидание ответа и удаляет запрос из словаря.
        /// </summary>
        private async Task StartTimeoutTimerAsync(
            string requestKey,
            TimeSpan timeout,
            TaskCompletionSource<(int, byte[])> tcs,
            CancellationToken ct)
        {
            try
            {
                await Task.Delay(timeout, ct);

                if (tcs.TrySetException(
                    new TimeoutException(
                        $"Брокер не ответил для ключа '{requestKey}' за {timeout.TotalSeconds} сек.")))
                {
                    _pendingRequests.TryRemove(requestKey, out _);
                }
            }
            catch (TaskCanceledException)
            {
            }
        }

        /// <summary>
        /// Обрабатывает появление файла ответа.
        /// </summary>
        private void HandleResponseFile(string path)
        {
            string key = Path.GetFileNameWithoutExtension(path);

            if (!_pendingRequests.TryRemove(key, out var tcs))
                return;

            try
            {
                using var reader = new StreamReader(path);
                string? statusLine = reader.ReadLine();

                if (!int.TryParse(statusLine, out int statusCode))
                    throw new FormatException("Некорректный HTTP-код в ответе брокера.");

                string body = reader.ReadToEnd();
                tcs.TrySetResult((statusCode, Encoding.UTF8.GetBytes(body)));
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
            finally
            {
                DeleteFileSafe(path);
                DeleteFileSafe(Path.Combine(_brokerDirectory, $"{key}.req"));
            }
        }

        /// <summary>
        /// Пытается удалить файл, игнорируя ошибки.
        /// </summary>
        private static void DeleteFileSafe(string filePath)
        {
            try
            {
                if (File.Exists(filePath))
                    File.Delete(filePath);
            }
            catch
            {
            }
        }

        public ValueTask DisposeAsync()
        {
            _responseWatcher.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
