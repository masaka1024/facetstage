namespace FacetStage.Fx;

// The numbers are those of d3d9types.h, so values from .fx files and from recorded frames can be cast directly.

/// <summary>D3DCULL: which winding is thrown away, as seen on the screen.</summary>
public enum D3D9Cull { None = 1, Cw = 2, Ccw = 3 }

/// <summary>D3DFILLMODE.</summary>
public enum D3D9Fill { Point = 1, Wireframe = 2, Solid = 3 }

/// <summary>D3DCMPFUNC.</summary>
public enum D3D9Compare { Never = 1, Less, Equal, LessEqual, Greater, NotEqual, GreaterEqual, Always }

/// <summary>D3DSTENCILOP.</summary>
public enum D3D9StencilOp { Keep = 1, Zero, Replace, IncrSat, DecrSat, Invert, Incr, Decr }

/// <summary>D3DBLEND.</summary>
public enum D3D9Blend
{
    Zero = 1, One, SrcColor, InvSrcColor, SrcAlpha, InvSrcAlpha, DestAlpha, InvDestAlpha, DestColor, InvDestColor,
    SrcAlphaSat, BothSrcAlpha, BothInvSrcAlpha, BlendFactor, InvBlendFactor,
}

/// <summary>D3DBLENDOP.</summary>
public enum D3D9BlendOp { Add = 1, Subtract, RevSubtract, Min, Max }

/// <summary>D3DTEXTUREFILTERTYPE. None is only meant for the mip filter, where it means "level 0 only".</summary>
public enum D3D9Filter { None = 0, Point = 1, Linear = 2, Anisotropic = 3 }

/// <summary>D3DTEXTUREADDRESS.</summary>
public enum D3D9Address { Wrap = 1, Mirror, Clamp, Border, MirrorOnce }
