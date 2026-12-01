using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

#if !NETFRAMEWORK
[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]
#endif

namespace BimTd.Core
{
    public static class Clock
    {
        public static long UnixMilliseconds { get { return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds; } }
    }
    public static class JsonCodec
    {
        public static string Write<T>(T value)
        {
            using (var stream = new MemoryStream())
            { new DataContractJsonSerializer(typeof(T)).WriteObject(stream, value); return Encoding.UTF8.GetString(stream.ToArray()); }
        }
        public static T Read<T>(string value)
        {
            using (var stream = new MemoryStream(new UTF8Encoding(false, true).GetBytes(value)))
            { return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream); }
        }
    }
    [DataContract] public class Endpoint
    {
        [DataMember] public int protocol = 1;
        [DataMember] public int pid;
        [DataMember] public string processStartedUtc;
        [DataMember] public string year;
        [DataMember] public string session;
        [DataMember] public string token;
        [DataMember] public int port;
        [DataMember] public string version = "0.3.0";
        [DataMember] public bool desktopPresence = true;
    }
    [DataContract] public class BridgeRequest
    {
        [DataMember] public string id;
        [DataMember] public string token;
        [DataMember] public string session;
        [DataMember] public string operation;
        [DataMember] public string desktopClient;
        [DataMember] public int limit;
        [DataMember] public int offset;
        [DataMember] public long deadlineUnixMs;
        [DataMember] public string documentKey;
        [DataMember] public RenameChange[] changes;
        [DataMember] public bool? dryRun;
        [DataMember] public string code;
        [DataMember] public string members;
        [DataMember] public string dataJson;
        [DataMember] public string mode;
        [DataMember] public string transactionName;
        [DataMember] public bool? compileOnly;
        [DataMember] public string command;
        [DataMember] public string query;
        [DataMember] public bool? execute;
        [IgnoreDataMember] public CompilationInfo PreparedScript;
        [IgnoreDataMember] public Func<bool> IsCurrent;
        public bool IsValidNow { get { return deadlineUnixMs > Clock.UnixMilliseconds && (IsCurrent == null || IsCurrent()); } }
    }
    [DataContract] public class BridgeError
    {
        [DataMember] public string code;
        [DataMember] public string message;
    }
    [DataContract] public class ConnectionInfo
    {
        [DataMember] public string name = "BIM TD";
        [DataMember] public string version = "0.3.0";
        [DataMember] public bool desktopPresence = true;
        [DataMember] public int pid;
        [DataMember] public string processStartedUtc;
        [DataMember] public string year;
        [DataMember] public string session;
        [DataMember] public string observedUtc;
    }
    [DataContract] public class DocumentInfo
    {
        [DataMember] public string title;
        [DataMember] public string key;
        [DataMember] public bool isFamily;
        [DataMember] public bool isModified;
        [DataMember] public bool isWorkshared;
        [DataMember] public bool isReadOnly;
        [DataMember] public string revitVersion;
        [DataMember] public string revitBuild;
        [DataMember] public ViewInfo view;
    }
    [DataContract] public class ViewInfo
    {
        [DataMember] public long id;
        [DataMember] public string name;
        [DataMember] public string type;
        [DataMember] public int scale;
    }
    [DataContract] public class LevelInfo
    {
        [DataMember] public long id;
        [DataMember] public string name;
        [DataMember] public double elevationMm;
    }
    [DataContract] public class ElementInfo
    {
        [DataMember] public long id;
        [DataMember] public string uniqueId;
        [DataMember] public string name;
        [DataMember] public string category;
        [DataMember] public long typeId;
    }
    [DataContract] public class BridgeData
    {
        [DataMember] public string documentKey;
        [DataMember] public ConnectionInfo connection;
        [DataMember(EmitDefaultValue = false)] public string message;
        [DataMember] public bool? hasDocument;
        [DataMember(EmitDefaultValue = false)] public DocumentInfo document;
        [DataMember(EmitDefaultValue = false)] public LevelInfo[] levels;
        [DataMember(EmitDefaultValue = false)] public ElementInfo[] elements;
        [DataMember(EmitDefaultValue = false)] public FloorPlanInfo[] floorPlans;
        [DataMember(EmitDefaultValue = false)] public RenameChange[] renamed;
        [DataMember] public bool dryRun;
        [DataMember] public int total;
        [DataMember] public bool truncated;
        [DataMember(EmitDefaultValue = false)] public int? nextOffset;
        [DataMember] public bool committed;
        [DataMember] public bool effectOccurred;
        [DataMember(EmitDefaultValue=false)] public CompilationInfo compilation;
        [DataMember(EmitDefaultValue=false)] public ExecutionInfo execution;
        [DataMember(EmitDefaultValue=false)] public CapabilitiesInfo capabilities;
        [DataMember(EmitDefaultValue=false)] public CommandInfo[] commands;
        [DataMember(EmitDefaultValue=false)] public RibbonInfo[] ribbon;
        [DataMember] public bool available;
        [DataMember] public bool posted;
    }
    [DataContract] public class RenameChange
    {
        [DataMember] public string viewId;
        [DataMember] public string expectedName;
        [DataMember] public string newName;
    }
    [DataContract] public class FloorPlanInfo
    {
        [DataMember] public string id;
        [DataMember] public string name;
        [DataMember] public string levelId;
        [DataMember] public string levelName;
        [DataMember] public string primaryViewId;
    }
    [DataContract] public class BridgeResponse
    {
        [DataMember] public string id;
        [DataMember] public bool ok;
        [DataMember(EmitDefaultValue = false)] public BridgeData result;
        [DataMember(EmitDefaultValue = false)] public BridgeError error;
        public static BridgeResponse Success(string id, BridgeData data) { return new BridgeResponse { id = id, ok = true, result = data }; }
        public static BridgeResponse Failure(string id, string code, string message) { return new BridgeResponse { id = id, ok = false, error = new BridgeError { code = code, message = message } }; }
    }
}
