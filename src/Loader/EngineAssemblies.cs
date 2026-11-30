using System;
using System.Collections.Generic;
using System.Reflection;

namespace BimTd.Loader
{
    // Byte-loaded scripts have no probing path. Resolve only exact engine identities loaded by this loader.
    public sealed class EngineAssemblies : IDisposable
    {
        readonly Dictionary<string, Assembly> engines = new Dictionary<string, Assembly>(StringComparer.Ordinal);
        public EngineAssemblies() { AppDomain.CurrentDomain.AssemblyResolve += Resolve; }
        public Assembly Load(string path)
        {
            var assembly = Assembly.LoadFrom(path);
            lock (engines) { engines[assembly.FullName] = assembly; }
            return assembly;
        }
        Assembly Resolve(object sender, ResolveEventArgs args)
        {
            Assembly assembly;
            lock (engines) { return engines.TryGetValue(args.Name, out assembly) ? assembly : null; }
        }
        public void Dispose() { AppDomain.CurrentDomain.AssemblyResolve -= Resolve; }
    }
}
