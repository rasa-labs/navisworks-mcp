using System;
using System.Threading;
using System.Windows.Forms;

namespace NavisworksMcp.Plugin.Pipe
{
    /// <summary>
    /// The Navisworks API may only be used on the main (UI) thread. Pipe requests arrive on worker
    /// threads, so every API call is marshalled through a hidden control created on the UI thread.
    /// </summary>
    internal static class UiDispatcher
    {
        private static Control _control;

        /// <summary>Must be called on the Navisworks UI thread (plugin OnLoaded).</summary>
        public static void Initialize()
        {
            if (_control != null) return;
            _control = new Control();
            _control.CreateControl();
            _ = _control.Handle; // force handle creation on this thread
        }

        public static void Shutdown()
        {
            var c = _control;
            _control = null;
            try { c?.Dispose(); } catch { /* shutting down */ }
        }

        public static bool IsReady => _control != null && _control.IsHandleCreated && !_control.IsDisposed;

        /// <summary>Run on the UI thread and wait for the result, up to the timeout.</summary>
        public static T Invoke<T>(Func<T> func, TimeSpan timeout)
        {
            var c = _control ?? throw new InvalidOperationException("Navisworks UI dispatcher is not initialized.");
            if (!c.InvokeRequired) return func();

            T result = default;
            Exception error = null;
            using (var done = new ManualResetEventSlim(false))
            {
                c.BeginInvoke(new Action(() =>
                {
                    try { result = func(); }
                    catch (Exception ex) { error = ex; }
                    finally { try { done.Set(); } catch (ObjectDisposedException) { } }
                }));

                if (!done.Wait(timeout))
                    throw new CommandException(
                        $"Navisworks did not respond within {timeout.TotalSeconds:0} s. It may be busy (open dialog, long operation). The command may still complete.");
            }

            if (error != null)
            {
                if (error is CommandException) throw error;
                throw new CommandException(error.GetType().Name + ": " + error.Message);
            }
            return result;
        }

        /// <summary>Queue work on the UI thread without waiting.</summary>
        public static void Post(Action action)
        {
            var c = _control ?? throw new InvalidOperationException("Navisworks UI dispatcher is not initialized.");
            c.BeginInvoke(action);
        }
    }
}
