// One of the generated game assemblies defines these attributes without the constructors the C# compiler needs for
// nullable annotations; local definitions take precedence.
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
