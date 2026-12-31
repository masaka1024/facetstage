using Vortice.Direct3D12;

namespace FacetStage.Render;

/// <summary>
/// Gets finished pictures back one after the other, while the next ones are already being drawn: the graphics card copies each into memory that the CPU can read, and nobody waits before
/// that memory is needed again. The pictures come in the order in which they went in.
/// </summary>
public sealed class PictureReader : IDisposable
{
    private readonly Gpu _gpu;
    private readonly int _width, _height;
    private readonly ID3D12Resource[] _buffers;

    /// <summary>What has to be finished before each one can be read.</summary>
    private readonly ulong[] _submissions;

    private PlacedSubresourceFootPrint _layout;
    private long _begun, _taken;

    /// <param name="slots">How many pictures can be on their way at a time.</param>
    /// <exception cref="GpuException">There is no memory for it.</exception>
    public PictureReader(Gpu gpu, int width, int height, int slots)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slots);
        (_gpu, _width, _height, _buffers, _submissions) = (gpu, width, height, new ID3D12Resource[slots], new ulong[slots]);
        using var like = gpu.CreateTarget(width, height, D3D9Format.A8R8G8B8);
        _layout = TextureTransfer.Layout(gpu.Device, like, 0, 1, out var size)[0];
        try
        {
            for (var i = 0; i < slots; i++)
            {
                _buffers[i] = gpu.Guard("画像の読み出しの準備", () => gpu.Device.CreateCommittedResource(HeapType.Readback, ResourceDescription.Buffer(size), ResourceStates.CopyDest));
                if (gpu.Garbage is not null)
                {
                    var bytes = new byte[size];
                    gpu.FillWithGarbage(bytes);
                    _buffers[i].SetData<byte>(bytes, 0);
                }
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Pictures that went in and have not come out.</summary>
    public int Count => (int)(_begun - _taken);

    public bool IsFull => Count == _buffers.Length;

    /// <summary>Does not wait. The texture can be drawn to again at once.</summary>
    /// <param name="picture">A8R8G8B8 in the size of this object, with one sample.</param>
    public void Begin(GpuTexture picture)
    {
        if (IsFull)
        {
            throw new InvalidOperationException("Take a picture first.");
        }

        if ((picture.Width, picture.Height, picture.Format, picture.Samples) != (_width, _height, D3D9Format.A8R8G8B8, 1))
        {
            throw new ArgumentException("The picture has another size or format.", nameof(picture));
        }

        var slot = _begun % _buffers.Length;
        _gpu.Submit(context =>
        {
            context.Transition(picture, ResourceStates.CopySource, 0);
            context.List.CopyTextureRegion(new TextureCopyLocation(_buffers[slot], _layout), 0, 0, 0, new TextureCopyLocation(picture.Resource, 0));
        });
        _submissions[slot] = _gpu.LastSubmission;
        _begun++;
    }

    /// <summary>Waits for the oldest picture and gives it.</summary>
    /// <param name="bgra">Gets the top row first, without gaps: blue, green, red and opacity.</param>
    /// <exception cref="GpuException">The graphics card is lost, and the pictures on their way with it.</exception>
    public unsafe void Take(Span<byte> bgra)
    {
        if (Count == 0)
        {
            throw new InvalidOperationException("There is no picture.");
        }

        var row = _width * 4;
        if (bgra.Length != (long)row * _height)
        {
            throw new ArgumentException($"{bgra.Length} bytes.", nameof(bgra));
        }

        var slot = _taken % _buffers.Length;
        _gpu.WaitFor(_submissions[slot]);
        var buffer = _buffers[slot];
        void* pointer = null;
        _gpu.Guard<object?>("画像の読み出し", () =>
        {
            void* mapped;
            buffer.Map(0, &mapped).CheckError();
            pointer = mapped;
            return null;
        });
        try
        {
            for (var y = 0; y < _height; y++)
            {
                new ReadOnlySpan<byte>((byte*)pointer + _layout.Offset + ((long)y * _layout.Footprint.RowPitch), row).CopyTo(bgra[(y * row)..]);
            }
        }
        finally
        {
            buffer.Unmap(0, new Vortice.Direct3D12.Range(0, 0));
        }

        _taken++;
    }

    public void Dispose()
    {
        foreach (var buffer in _buffers)
        {
            if (buffer is not null)
            {
                _gpu.Release(buffer);
            }
        }

        Array.Clear(_buffers);
    }
}
