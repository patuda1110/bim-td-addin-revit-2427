using System;

namespace BimTd.Loader
{
    public interface IRuntime
    {
        bool IsRunning { get; }
        void Start();
        void Stop();
        void Connect();
    }
    public sealed class RuntimeSlot
    {
        public IRuntime Current { get; private set; }
        public bool IsFaulted { get; private set; }
        public RuntimeSlot(IRuntime current) { Current = current; }
        public void Replace(IRuntime next)
        {
            if (IsFaulted) throw new InvalidOperationException("Restart Revit before loading another engine.");
            if (next == null) throw new ArgumentNullException("next");
            var previous = Current;
            bool connected = previous != null && previous.IsRunning;
            try { if (previous != null) previous.Stop(); }
            catch (Exception ex) { IsFaulted = true; throw new InvalidOperationException("Unable to stop the current engine. The update was not started. Restart Revit.", ex); }
            Current = null;
            try { next.Start(); if (connected) next.Connect(); Current = next; }
            catch (Exception startError)
            {
                try { next.Stop(); }
                catch (Exception cleanupError) { IsFaulted = true; Current = next; throw new InvalidOperationException("The update failed and cleanup could not be completed. Restart Revit before reconnecting.", new AggregateException(startError, cleanupError)); }
                try { if (previous != null) { previous.Start(); if (connected) previous.Connect(); Current = previous; } }
                catch (Exception restoreError) { IsFaulted = true; Current = previous; throw new InvalidOperationException("The update failed and the previous engine could not be restored. Restart Revit.", new AggregateException(startError, restoreError)); }
                throw new InvalidOperationException(previous == null ? "The engine could not be started." : "The update failed. The previous engine has been restored.", startError);
            }
        }
    }
}
