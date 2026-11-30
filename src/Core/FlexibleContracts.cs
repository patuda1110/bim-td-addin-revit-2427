using System;
using System.Runtime.Serialization;
namespace BimTd.Core
{
    [DataContract] public class CompilationInfo
    {
        [DataMember] public bool success;
        [DataMember] public bool cacheHit;
        [DataMember] public string sourceHash;
        [DataMember] public string compiler;
        [DataMember] public string runtime;
        [DataMember] public string[] diagnostics;
        [IgnoreDataMember] public string AssemblyPath;
        [IgnoreDataMember] public string AssemblySha256;
    }
    [DataContract] public class ExecutionInfo
    {
        [DataMember] public string mode;
        [DataMember] public string state;
        [DataMember] public string resultJson;
        [DataMember] public long elapsedMs;
        [DataMember] public string note;
    }
    [DataContract] public class CapabilitiesInfo
    {
        [DataMember] public string runtime;
        [DataMember] public string revitVersion;
        [DataMember] public string compiler;
        [DataMember] public bool compilerAvailable;
        [DataMember] public string compilerDiagnostic;
        [DataMember] public string[] operations;
        [DataMember] public int loadedScripts;
        [DataMember] public int scriptLimit;
        [DataMember] public string scriptTrust;
        [DataMember] public string cancellation;
        [DataMember] public string ribbonPolicy;
    }
    [DataContract] public class CommandInfo
    {
        [DataMember] public string name;
        [DataMember] public string commandId;
        [DataMember] public bool available;
        [DataMember] public string availability;
    }
    [DataContract] public class RibbonInfo
    {
        [DataMember] public string tab;
        [DataMember] public string panel;
        [DataMember] public string name;
        [DataMember] public string id;
        [DataMember] public bool? enabled;
        [DataMember] public bool? visible;
        [DataMember] public string kind;
    }
    public sealed class CompilerConfiguration
    {
        public string CacheRoot;
        public string Runtime;
        public string[] AdditionalReferences;
    }
}
