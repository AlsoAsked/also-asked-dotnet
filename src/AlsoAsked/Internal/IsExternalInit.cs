#if !NET5_0_OR_GREATER
namespace System.Runtime.CompilerServices;

// Lets the netstandard2.0 build declare init-only setters. No XML doc comment, so both assets ship the same XML docs.
internal static class IsExternalInit { }
#endif
