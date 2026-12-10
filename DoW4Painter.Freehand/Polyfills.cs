// The offline tests call the brush maths and the PNG code directly.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("FreehandTests")]

// A generated game assembly defines these attributes without the constructors the C# compiler needs for nullable
// annotations; local definitions take precedence (same as the painter mod's Polyfills.cs).
namespace System.Runtime.CompilerServices
{
  [AttributeUsage(AttributeTargets.All, Inherited = false)]
  internal sealed class NullableAttribute : Attribute
  {
    public readonly byte[] NullableFlags;
    public NullableAttribute(byte flag) => NullableFlags = new[] { flag };
    public NullableAttribute(byte[] flags) => NullableFlags = flags;
  }

  [AttributeUsage(AttributeTargets.All, Inherited = false)]
  internal sealed class NullableContextAttribute : Attribute
  {
    public readonly byte Flag;
    public NullableContextAttribute(byte flag) => Flag = flag;
  }
}
