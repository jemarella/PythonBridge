using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using System.Text.Json;
using RelayServices.Shared;
using RelayServices.Models.Event;
using RelayServices.Models.TcxClones;

namespace VoIPToolsBridge
{
    public class EventProcessor
    {
        private readonly ILogger<EventProcessor> _logger;
        private readonly IConfiguration _configuration;
        private Action<string> _sendToPythonCallback;
        
        // Relay client (from the sample)
        public static Client? RsClient { get; set; }
        public string? IsAuthorized { get; set; }
        
        // Connection Events (from the sample)
        private ConnectionInsertEvents connectionInsertEvents;
        private ConnectionUpdateEvents connectionUpdateEvents;
        private ConnectionDeleteEvents connectionDeleteEvents;
        
        // Add more event types as needed
        private RecordingEvents recordingEvents;
        private VoicemailEvents voicemailEvents;
        private CdrEvents cdrEvents;
        private PresenceUpdateEvents presenceUpdateEvents;
        private QueueLoginStatusUpdateEvents queueLoginStatusUpdateEvents;
        private TcxInsertEvents tcxInsertEvents;
        private TcxUpdateEvents tcxUpdateEvents;
        private TcxDeleteEvents tcxDeleteEvents;

        public EventProcessor(ILogger<EventProcessor> logger, IConfiguration configuration)
        {
            _logger = logger;
            _configuration = configuration;
        }

        public async Task<bool> InitializeAsync(Action<string> sendToPythonCallback)
        {
            _sendToPythonCallback = sendToPythonCallback;
            
            _logger.LogInformation("Initializing Event Processor...");
            
            // Initialize RelayServices connection using pattern from sample
            if (!await InitializeRelayServicesAsync())
            {
                _logger.LogError("Failed to initialize RelayServices");
                return false;
            }
            
            // Subscribe to events based on configuration
            await SubscribeToEventsAsync();
            
            return true;
        }

        private async Task<bool> InitializeRelayServicesAsync()
        {
            try
            {
                _logger.LogInformation("Initializing RelayServices Client...");
                
                // Initialize RelayServices client (from sample)
                RsClient = new Client();
                _logger.LogDebug("Client created successfully");
                
                // Check authorization (from sample)
                _logger.LogDebug("Calling IsAuthorised()...");
                string authorized = await RsClient.IsAuthorised();
                _logger.LogDebug($"IsAuthorised returned: {authorized}");
                
                if (authorized == null)
                {
                    _logger.LogError("IsAuthorised returned null!");
                    IsAuthorized = "Relay authentication failed - null response";
                    return false;
                }
                else if (authorized.ToLower() == "unauthorized")
                {
                    IsAuthorized = "Relay authentication failed. Please update JWT Key";
                    _logger.LogError(IsAuthorized);
                    _logger.LogError($"Raw response: {authorized}");
                    return false;
                }
                else
                {
                    IsAuthorized = "Relay authentication successful";
                    _logger.LogInformation(IsAuthorized);
                    _logger.LogInformation($"Response: {authorized}");
                    return true;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to initialize RelayServices");
                return false;
            }
        }

        private async Task SubscribeToEventsAsync()
        {
            var eventsToSubscribe = _configuration.GetSection("BridgeSettings:EventsToSubscribe").Get<List<string>>();
            var enableAll = bool.Parse(_configuration["BridgeSettings:EnableAllEvents"] ?? "false");

            _logger.LogInformation($"Subscribing to events: {string.Join(", ", eventsToSubscribe)}");

            foreach (var eventType in eventsToSubscribe)
            {
                try
                {
                    await SubscribeToEventAsync(eventType);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, $"Failed to subscribe to event: {eventType}");
                }
            }
        }

        private async Task SubscribeToEventAsync(string eventType)
        {
            switch (eventType.ToLower())
            {
                case "connectioninsert":
                    connectionInsertEvents = new ConnectionInsertEvents();
                    connectionInsertEvents.InsertEvent += HandleConnectionInsertEvent;
                    await connectionInsertEvents.ConnectToHub();
                    _logger.LogInformation("Subscribed to ConnectionInsert events");
                    break;
                    
                case "connectionupdate":
                    connectionUpdateEvents = new ConnectionUpdateEvents();
                    connectionUpdateEvents.UpdateEvent += HandleConnectionUpdateEvent;
                    await connectionUpdateEvents.ConnectToHub();
                    _logger.LogInformation("Subscribed to ConnectionUpdate events");
                    break;
                    
                case "connectiondelete":
                    connectionDeleteEvents = new ConnectionDeleteEvents();
                    connectionDeleteEvents.DeleteEvent += HandleConnectionDeleteEvent;
                    await connectionDeleteEvents.ConnectToHub();
                    _logger.LogInformation("Subscribed to ConnectionDelete events");
                    break;
                    
                case "recording":
                    recordingEvents = new RecordingEvents();
                    recordingEvents.RecordingEvent += HandleRecordingEvent;
                    await recordingEvents.ConnectToHub();
                    _logger.LogInformation("Subscribed to Recording events");
                    break;
                    
                case "voicemail":
                    voicemailEvents = new VoicemailEvents();
                    voicemailEvents.VoicemailEvent += HandleVoicemailEvent;
                    await voicemailEvents.ConnectToHub();
                    _logger.LogInformation("Subscribed to Voicemail events");
                    break;
                    
                case "presenceupdate":
                    presenceUpdateEvents = new PresenceUpdateEvents();
                    presenceUpdateEvents.UpdateEvent += HandlePresenceUpdateEvent;
                    await presenceUpdateEvents.ConnectToHub();
                    _logger.LogInformation("Subscribed to PresenceUpdate events");
                    break;

                case "tcxupdate":
                    tcxUpdateEvents = new TcxUpdateEvents();
                    tcxUpdateEvents.UpdateEvent += HandleTcxUpdateEvent;
                    await tcxUpdateEvents.ConnectToHub();
                    _logger.LogInformation("Subscribed to TcxUpdate events");
                    break;    

                case "cdr":
                    cdrEvents = new CdrEvents();
                    cdrEvents.CdrEvent += HandleCdrEvent;
                    await cdrEvents.ConnectToHub();
                    _logger.LogInformation("Subscribed to CDR events");
                    break;
                    
                default:
                    _logger.LogWarning($"Unknown event type: {eventType}");
                    break;
            }
        }

        // Event handlers that forward events to Python
        private void HandleConnectionInsertEvent(object sender, ConnectionEventArgs e)
        {
            try
            {
                var activeConnection = e.ActiveConnection;
                var eventData = new
                {
                    EventType = "ConnectionInsert",
                    Timestamp = DateTime.UtcNow,
                    CallId = activeConnection?.CallID,
                    ConnectionId = activeConnection?.CallConnectionID,
                    DnNumber = activeConnection?.DN?.Number,
                    ExternalParty = activeConnection?.ExternalParty,
                    InternalParty = activeConnection?.InternalParty?.Number,
                    Status = activeConnection?.Status.ToString(), // FIX: No ? on Status
                    IsInbound = activeConnection?.IsInbound,
                    AttachedData = activeConnection?.AttachedData,
                    // Include all properties from the sample's PrepareConnectionProperties method
                    ConnectionInfo = PrepareConnectionProperties(activeConnection)
                };
                
                SendEventToPython(eventData);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in HandleConnectionInsertEvent");
            }
        }

        private void HandleConnectionUpdateEvent(object sender, ConnectionEventArgs e)
        {
            try
            {
                var activeConnection = e.ActiveConnection;
                var eventData = new
                {
                    EventType = "ConnectionUpdate",
                    Timestamp = DateTime.UtcNow,
                    CallId = activeConnection?.CallID,
                    ConnectionId = activeConnection?.CallConnectionID,
                    DnNumber = activeConnection?.DN?.Number,
                    Status = activeConnection?.Status.ToString(), // FIX: No ? on Status
                    IsInbound = activeConnection?.IsInbound,
                    ConnectionInfo = PrepareConnectionProperties(activeConnection)
                };
                
                SendEventToPython(eventData);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in HandleConnectionUpdateEvent");
            }
        }

        private void HandleConnectionDeleteEvent(object sender, ConnectionEventArgs e)
        {
            try
            {
                var activeConnection = e.ActiveConnection;
                var eventData = new
                {
                    EventType = "ConnectionDelete",
                    Timestamp = DateTime.UtcNow,
                    CallId = activeConnection?.CallID,
                    ConnectionId = activeConnection?.CallConnectionID,
                    HistoryId = activeConnection?.HistoryIDOfTheCall,
                    ConnectionInfo = PrepareConnectionProperties(activeConnection)
                };
                
                SendEventToPython(eventData);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in HandleConnectionDeleteEvent");
            }
        }

        private void HandleRecordingEvent(object sender, RecordingEventArgs e)
        {
            try
            {
                // Check what properties RecordingEventArgs actually has
                var eventData = new
                {
                    EventType = "Recording",
                    Timestamp = DateTime.UtcNow,
                    HasData = e != null,
                    EventTypeName = e?.GetType().Name ?? "null"
                };
                
                _logger.LogInformation($"Recording event received");
                
                SendEventToPython(eventData);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in HandleRecordingEvent");
            }
        }

        private void HandleVoicemailEvent(object sender, VoicemailEventArgs e)
        {
            try
            {
                // Minimal approach - just send basic info
                var eventData = new
                {
                    EventType = "Voicemail",
                    Timestamp = DateTime.UtcNow,
                    HasData = e != null,
                    EventTypeName = e?.GetType().Name ?? "null"
                };
                
                _logger.LogInformation($"Voicemail event received");
                
                SendEventToPython(eventData);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in HandleVoicemailEvent");
            }
        }
        private void HandlePresenceUpdateEvent(object sender, PresenceEventArgs e)
        {
            try
            {
                // Instead of trying to access e.Presence, let's serialize what we have
                var eventData = new
                {
                    EventType = "PresenceUpdate",
                    Timestamp = DateTime.UtcNow,
                    // Try to get the raw data - the actual structure might be different
                    RawData = e?.ToString(), // This might give us something useful
                    EventArgsType = e?.GetType().Name,
                    // Try common properties - adjust based on actual class structure
                    Extension = GetPropertyValue(e, "Extension"),
                    Status = GetPropertyValue(e, "Status"),
                    DnNumber = GetPropertyValue(e, "DnNumber"),
                    PresenceStatus = GetPropertyValue(e, "PresenceStatus")
                };
                
                SendEventToPython(eventData);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in HandlePresenceUpdateEvent");
            }
        }
        private void HandleTcxUpdateEvent(object sender, NotificationEventArgs e)
        {
            try
            {
                // Instead of trying to access e.Presence, let's serialize what we have
                var eventData = new
                {
                    EventType = "TcxUpdate",
                    Timestamp = DateTime.UtcNow,
                    // Try to get the raw data - the actual structure might be different
                    RawData = e?.ToString(), // This might give us something useful
                    EventArgsType = e?.GetType().Name,
                    // Try common properties - adjust based on actual class structure
                    Extension = GetPropertyValue(e, "Extension"),
                    Status = GetPropertyValue(e, "Status"),
                    DnNumber = GetPropertyValue(e, "DnNumber"),
                    PresenceStatus = GetPropertyValue(e, "PresenceStatus")
                };
                
                SendEventToPython(eventData);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in HandleTcxUpdateEvent");
            }
        }


        private void HandleCdrEvent(object sender, CdrEventArgs e)
        {
            try
            {
                // Minimal approach
                var eventData = new
                {
                    EventType = "CDR",
                    Timestamp = DateTime.UtcNow,
                    HasData = e != null,
                    EventTypeName = e?.GetType().Name ?? "null"
                };
                
                _logger.LogInformation($"CDR event received");
                
                SendEventToPython(eventData);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in HandleCdrEvent");
            }
        }

        // Helper method to safely get property values using reflection
        private object GetPropertyValue(object obj, string propertyName)
        {
            if (obj == null) return null;
            
            try
            {
                var property = obj.GetType().GetProperty(propertyName);
                if (property != null)
                {
                    return property.GetValue(obj);
                }
                
                // Try with different casing
                property = obj.GetType().GetProperty(propertyName, 
                    System.Reflection.BindingFlags.IgnoreCase | 
                    System.Reflection.BindingFlags.Public | 
                    System.Reflection.BindingFlags.Instance);
                
                return property?.GetValue(obj);
            }
            catch
            {
                return null;
            }
        }

        // Method from the sample to prepare connection properties
        private string PrepareConnectionProperties(RelayServices.Models.TcxClones.ActiveConnection con)
        {
            if (con == null) return "No connection data";
            
            try
            {
                string conInfo = "";
                conInfo += $"HistoryIDOfTheCall: {con.HistoryIDOfTheCall}";
                
                if (con.AttachedData != null)
                {
                    conInfo += " | AttachedData: {";
                    foreach (var kvp in con.AttachedData)
                    {
                        conInfo += $"{kvp.Key}: {kvp.Value}, ";
                    }
                    conInfo = conInfo.TrimEnd(',', ' ') + "}";
                }
                
                conInfo += $" | DN.Number: {con.DN?.Number}";
                conInfo += $" | ExternalParty: {con.ExternalParty}";
                conInfo += $" | InternalParty: {con.InternalParty?.Number}";
                conInfo += $" | DN.ActualTypeName: {con.DN?.ActualTypeName}";
                conInfo += $" | CallConnectionID: {con.CallConnectionID}";
                conInfo += $" | Status: {con.Status}"; // Status is an enum, not nullable
                conInfo += $" | IsInbound: {con.IsInbound}";
                conInfo += $" | ID: {con.ID}";
                conInfo += $" | CallID: {con.CallID}";
                
                return conInfo;
            }
            catch (Exception ex)
            {
                return $"Error preparing connection properties: {ex.Message}";
            }
        }

        private void SendEventToPython(object eventData)
        {
            try
            {
                var json = JsonSerializer.Serialize(eventData, new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    WriteIndented = false
                });
                
                _sendToPythonCallback?.Invoke(json);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to serialize event for Python");
            }
        }
    }
}