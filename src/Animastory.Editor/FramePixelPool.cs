namespace Animastory;

// Reuse a small number of exact-sized staging arrays without keeping large projects alive.
internal sealed class FramePixelPool(int maxArrays, int maxBytes)
{
    private readonly object gate = new();
    private readonly List<byte[]> arrays = [];
    private int bytes;

    internal byte[] Rent(int length)
    {
        lock (gate)
        {
            var index = arrays.FindIndex(array => array.Length == length);
            if (index >= 0)
            {
                var result = arrays[index];
                arrays.RemoveAt(index);
                bytes -= result.Length;
                return result;
            }
        }
        return new byte[length];
    }

    internal void Return(byte[] array)
    {
        lock (gate)
        {
            if (arrays.Count >= maxArrays || array.Length > maxBytes - bytes) return;
            arrays.Add(array);
            bytes += array.Length;
        }
    }
}
