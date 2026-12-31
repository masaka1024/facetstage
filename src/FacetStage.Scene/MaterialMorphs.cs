using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <summary>
/// The materials of a model with its material morphs. All multiplications are collected apart from all additions, so that the result is
/// value * multiply + add whatever the order of the morphs.
/// </summary>
internal sealed class MaterialMorphs
{
    private readonly ModelData _model;

    /// <summary>The material morphs, and the weights that <see cref="States"/> were calculated with.</summary>
    private readonly int[] _morphs;
    private readonly float[] _weights;

    private readonly Values[] _multiply, _add;

    public MaterialMorphs(ModelData model)
    {
        _model = model;
        _morphs = [.. Enumerable.Range(0, model.Morphs.Length).Where(i => model.Morphs[i].Type == MorphType.Material)];
        _weights = new float[_morphs.Length];
        _multiply = new Values[model.Materials.Length];
        _add = new Values[model.Materials.Length];
        States = [.. model.Materials.Select(_ => new MaterialState())];
        Calculate();
    }

    /// <summary>One for each material, always the same objects.</summary>
    public MaterialState[] States { get; }

    /// <summary>Does nothing as long as the weights of the material morphs stay the same.</summary>
    /// <param name="weights">For each morph of the model, with what group morphs pass on.</param>
    public void Apply(ReadOnlySpan<float> weights)
    {
        var isChanged = false;
        for (var i = 0; i < _morphs.Length; i++)
        {
            isChanged |= _weights[i] != weights[_morphs[i]];
            _weights[i] = weights[_morphs[i]];
        }

        if (isChanged)
        {
            Calculate();
        }
    }

    private void Calculate()
    {
        Array.Fill(_multiply, new Values(1));
        Array.Fill(_add, new Values(0));
        for (var i = 0; i < _morphs.Length; i++)
        {
            if (_weights[i] == 0)
            {
                continue;
            }

            foreach (var offset in _model.Morphs[_morphs[i]].Materials)
            {
                var (first, last) = offset.Material == -1 ? (0, States.Length - 1) : (offset.Material, offset.Material);
                for (var material = first; material <= last; material++)
                {
                    if (offset.Operation == 0)
                    {
                        _multiply[material].Multiply(offset, _weights[i]);
                    }
                    else
                    {
                        _add[material].Add(offset, _weights[i]);
                    }
                }
            }
        }

        for (var i = 0; i < States.Length; i++)
        {
            var (state, material) = (States[i], _model.Materials[i]);
            ref readonly var multiply = ref _multiply[i];
            ref readonly var add = ref _add[i];
            state.Diffuse = (material.Diffuse * multiply.Diffuse) + add.Diffuse;
            state.Specular = (material.Specular * multiply.Specular) + add.Specular;
            state.SpecularPower = (material.SpecularPower * multiply.SpecularPower) + add.SpecularPower;
            state.Ambient = (material.Ambient * multiply.Ambient) + add.Ambient;
            state.EdgeColor = (material.EdgeColor * multiply.EdgeColor) + add.EdgeColor;
            state.EdgeSize = (material.EdgeSize * multiply.EdgeSize) + add.EdgeSize;
            (state.TextureMultiply, state.TextureAdd) = (multiply.Texture, add.Texture);
            (state.SphereMultiply, state.SphereAdd) = (multiply.Sphere, add.Sphere);
            (state.ToonMultiply, state.ToonAdd) = (multiply.Toon, add.Toon);
        }
    }

    private struct Values(float start)
    {
        public Vector4 Diffuse = new(start), EdgeColor = new(start), Texture = new(start), Sphere = new(start), Toon = new(start);
        public Vector3 Specular = new(start), Ambient = new(start);
        public float SpecularPower = start, EdgeSize = start;

        public void Multiply(MaterialOffset o, float w)
        {
            Diffuse *= Vector4.Lerp(Vector4.One, o.Diffuse, w);
            Specular *= Vector3.Lerp(Vector3.One, o.Specular, w);
            SpecularPower *= float.Lerp(1, o.SpecularPower, w);
            Ambient *= Vector3.Lerp(Vector3.One, o.Ambient, w);
            EdgeColor *= Vector4.Lerp(Vector4.One, o.EdgeColor, w);
            EdgeSize *= float.Lerp(1, o.EdgeSize, w);
            Texture *= Vector4.Lerp(Vector4.One, o.Texture, w);
            Sphere *= Vector4.Lerp(Vector4.One, o.Sphere, w);
            Toon *= Vector4.Lerp(Vector4.One, o.Toon, w);
        }

        public void Add(MaterialOffset o, float w)
        {
            Diffuse += o.Diffuse * w;
            Specular += o.Specular * w;
            SpecularPower += o.SpecularPower * w;
            Ambient += o.Ambient * w;
            EdgeColor += o.EdgeColor * w;
            EdgeSize += o.EdgeSize * w;
            Texture += o.Texture * w;
            Sphere += o.Sphere * w;
            Toon += o.Toon * w;
        }
    }
}
