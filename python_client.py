import json
import time
import win32pipe
import win32file
import pywintypes

class VoIPToolsBridgeClient:
    def __init__(self, pipe_name="voiptools_bridge"):
        self.pipe_name = pipe_name
        self.pipe_handle = None
        self.running = False
        
    def connect(self, timeout=30):
        """Connect to the C# bridge via named pipe"""
        start_time = time.time()
        while time.time() - start_time < timeout:
            try:
                # CORRECTED: Use single backslashes with r prefix
                pipe_path = r"\\.\pipe\\" + self.pipe_name
                print(f"Attempting to connect to pipe: {pipe_path}")
                
                self.pipe_handle = win32file.CreateFile(
                    pipe_path,
                    win32file.GENERIC_READ,
                    0,  # No sharing
                    None,  # Default security
                    win32file.OPEN_EXISTING,
                    0,  # Default attributes
                    None  # No template file
                )
                print("Connected successfully!")
                self.running = True
                return True
                
            except pywintypes.error as e:
                error_code, function_name, error_message = e.args
                # Error 2 means FILE_NOT_FOUND - pipe doesn't exist yet
                if error_code == 2:
                    print(f"Pipe not found, retrying... (Error {error_code}: {error_message})")
                else:
                    print(f"Connection error {error_code}: {error_message}")
                time.sleep(1)
            except Exception as e:
                print(f"Unexpected error: {e}")
                time.sleep(1)
        
        print(f"Failed to connect after {timeout} seconds")
        return False
    
    def listen(self, callback=None):
        """Listen for events from the C# bridge"""
        if not self.pipe_handle:
            print("Not connected to pipe")
            return
            
        print("Listening for 3CX events...")
        print("Press Ctrl+C to stop")
        
        try:
            while self.running:
                try:
                    # Read from pipe (smaller buffer)
                    result, data = win32file.ReadFile(self.pipe_handle, 4096)
                    
                    if data:
                        message = data.decode('utf-8').strip()
                        if message:
                            self.process_message(message, callback)
                            
                except pywintypes.error as e:
                    error_code = e.args[0]
                    # Error 232 means pipe is busy/no data (ERROR_NO_DATA)
                    if error_code == 232:
                        time.sleep(0.1)  # Short sleep when no data
                        continue
                    elif error_code == 109:  # ERROR_BROKEN_PIPE
                        print("Pipe was disconnected")
                        break
                    else:
                        print(f"Pipe error {error_code}: {e.args[2]}")
                        break
                except Exception as e:
                    print(f"Read error: {e}")
                    time.sleep(0.1)
                        
        except KeyboardInterrupt:
            print("\nStopped by user")
        finally:
            self.disconnect()
    
    def process_message(self, message, callback=None):
        """Process incoming JSON message"""
        try:
            event = json.loads(message)
            event_type = event.get('eventType', 'Unknown')
            
            print(f"\n[{time.strftime('%H:%M:%S')}] {event_type}")
            
            # Handle different event types
            if event_type == "ConnectionInsert":
                print(f"📞 New call - ID: {event.get('callId', 'N/A')}")
                print(f"   From: {event.get('externalParty', 'Unknown')}")
                print(f"   To DN: {event.get('dnNumber', 'N/A')}")
                print(f"   Inbound: {event.get('isInbound', 'Unknown')}")
                
            elif event_type == "ConnectionUpdate":
                print(f"📊 Call update - ID: {event.get('callId', 'N/A')}")
                print(f"   Status: {event.get('status', 'Unknown')}")
                
            elif event_type == "ConnectionDelete":
                print(f"📴 Call ended - ID: {event.get('callId', 'N/A')}")
                print(f"   History ID: {event.get('historyId', 'N/A')}")
                
            elif event_type == "Recording":
                print(f"🎙️  Recording event")
                print(f"   File: {event.get('filePath', 'N/A')}")
                
            elif event_type == "Voicemail":
                print(f"📩 Voicemail event")
                print(f"   Type: {event.get('eventArgsType', 'N/A')}")
                
            elif event_type == "PresenceUpdate":
                print(f"👤 Presence update")
                print(f"   Extension: {event.get('extension', 'N/A')}")
                print(f"   Status: {event.get('status', 'N/A')}")
                
            elif event_type == "CDR":
                print(f"📋 CDR event")
                print(f"   File: {event.get('filePath', 'N/A')}")
                
            else:
                # For unknown events, print all data
                print(f"Unknown event type. Data: {json.dumps(event, indent=2)}")
            
            # Call custom callback if provided
            if callback:
                callback(event)
                
        except json.JSONDecodeError:
            print(f"Received non-JSON message: {message[:100]}...")
        except Exception as e:
            print(f"Error processing message: {e}")
            print(f"Raw message: {message}")
    
    def disconnect(self):
        """Disconnect from the pipe"""
        self.running = False
        if self.pipe_handle:
            try:
                win32file.CloseHandle(self.pipe_handle)
            except:
                pass
            self.pipe_handle = None
        print("Disconnected from bridge")

# Alternative connection method using win32pipe directly
def simple_connect():
    """Simpler connection approach"""
    try:
        # Simple string without extra escaping
        pipe_path = r"\\.\pipe\voiptools_bridge"
        print(f"Connecting to: {pipe_path}")
        
        handle = win32file.CreateFile(
            pipe_path,
            win32file.GENERIC_READ,
            0,
            None,
            win32file.OPEN_EXISTING,
            0,
            None
        )
        print("Connected!")
        return handle
    except Exception as e:
        print(f"Failed to connect: {e}")
        return None

# Example usage with custom handler
def custom_event_handler(event):
    """Your custom event processing logic"""
    event_type = event.get('eventType')
    print(f"Custom handler: {event_type} event received")
    
    # Add your business logic here
    if event_type == "ConnectionInsert":
        # Save to database, trigger actions, etc.
        print(f"   Processing call {event.get('callId')}")

if __name__ == "__main__":
    print("VoIPTools Bridge Python Client")
    print("=" * 40)
    
    # Check if C# bridge is running first
    print("Checking if C# bridge is running...")
    
    client = VoIPToolsBridgeClient()
    
    # Try to connect
    if client.connect(timeout=10):
        # Listen with custom handler
        print("\nConnected! Starting to listen for events...")
        client.listen(callback=custom_event_handler)
    else:
        print("\n" + "=" * 40)
        print("TROUBLESHOOTING:")
        print("1. Make sure the C# bridge is running first!")
        print("2. Run the C# program with: dotnet run")
        print("3. Check that the pipe name matches (default: voiptools_bridge)")
        print("4. Ensure you have permissions to access named pipes")
        print("=" * 40)