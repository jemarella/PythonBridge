using System;
using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;

namespace VoIPToolsBridge
{
    public class BridgeService : BackgroundService
    {
        private readonly ILogger<BridgeService> _logger;
        private readonly EventProcessor _eventProcessor;
        private NamedPipeServerStream _pipeServer;
        private StreamWriter _pipeWriter;
        private readonly BlockingCollection<string> _messageQueue = new();
        private readonly CancellationTokenSource _cts = new();

        public BridgeService(ILogger<BridgeService> logger, EventProcessor eventProcessor)
        {
            _logger = logger;
            _eventProcessor = eventProcessor;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("Starting VoIPTools Bridge Service...");

            // Initialize pipe server
            _pipeServer = new NamedPipeServerStream("voiptools_bridge", PipeDirection.Out);
            
            _logger.LogInformation("Waiting for Python client to connect...");
            await _pipeServer.WaitForConnectionAsync(stoppingToken);
            _logger.LogInformation("Python client connected!");

            _pipeWriter = new StreamWriter(_pipeServer) { AutoFlush = true };

            // Start message pump
            var messagePumpTask = Task.Run(() => MessagePump(stoppingToken), stoppingToken);

            // Initialize event processor with callback to send messages
            var initialized = await _eventProcessor.InitializeAsync((message) => SendToPython(message));
            
            if (!initialized)
            {
                _logger.LogError("Failed to initialize Event Processor. Bridge will not process events.");
                return;
            }

            _logger.LogInformation("Bridge service initialized and ready to process events");

            // Keep service running
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }

        private void MessagePump(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    if (_messageQueue.TryTake(out var message, 100, stoppingToken))
                    {
                        _pipeWriter.WriteLine(message);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error in message pump");
                }
            }
        }

        public void SendToPython(string message)
        {
            try
            {
                _messageQueue.Add(message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error sending message to Python queue");
            }
        }

        public override async Task StopAsync(CancellationToken cancellationToken)
        {
            _logger.LogInformation("Stopping VoIPTools Bridge Service...");
            _cts.Cancel();
            
            _pipeWriter?.Close();
            _pipeServer?.Close();
            
            await base.StopAsync(cancellationToken);
        }
    }
}