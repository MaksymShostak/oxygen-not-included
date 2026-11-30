#nullable enable
using System;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;

namespace OniPlayerTests
{
    /// <summary>Resolve actual Klei callers across Harmony wrappers without accepting a more distant ancestor.</summary>
    internal static class NativePatchCallers
    {
        internal static MethodBase? DirectCaller(MethodInfo target)
        {
            bool sawTarget = false;
            foreach (var frame in new StackTrace(false).GetFrames() ?? Array.Empty<StackFrame>())
            {
                var method = Harmony.GetOriginalMethodFromStackframe(frame) ?? frame.GetMethod();
                if (method == target) { sawTarget = true; continue; }
                if (sawTarget) return method;
            }
            return null;
        }

        internal static bool HasDirectCallers(MethodInfo target, MethodInfo immediate, MethodInfo outer)
        {
            int matched = 0;
            foreach (var frame in new StackTrace(false).GetFrames() ?? Array.Empty<StackFrame>())
            {
                var method = Harmony.GetOriginalMethodFromStackframe(frame) ?? frame.GetMethod();
                if (matched == 0) { if (method == target) matched = 1; continue; }
                if (matched == 1)
                {
                    if (method == target) continue;
                    if (method != immediate) return false;
                    matched = 2;
                }
                else if (method != immediate) return method == outer;
            }
            return false;
        }
    }
}
