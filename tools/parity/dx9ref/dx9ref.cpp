// Direct3D 9 reference: draws passes of an unmodified .fx through Microsoft's own d3d9.dll and D3DX9_43.dll
// (ID3DXEffect, the same library MMEffect.dll imports). No code of FacetStage is involved.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d9.h>
#include <string>
#include <vector>
#include <cstdio>
#include <cstring>

typedef LPCSTR D3DXHANDLE;
struct D3DXMACRO { LPCSTR Name, Definition; };
struct D3DXEFFECT_DESC { LPCSTR Creator; UINT Parameters, Techniques, Functions; };
struct D3DXPARAMETER_DESC { LPCSTR Name, Semantic; int Class, Type; UINT Rows, Columns, Elements, Annotations, StructMembers; DWORD Flags; UINT Bytes; };
struct D3DXTECHNIQUE_DESC { LPCSTR Name; UINT Passes, Annotations; };
struct D3DXPASS_DESC { LPCSTR Name; UINT Annotations; const DWORD *Vs, *Ps; };
struct ID3DXBuffer : IUnknown { virtual LPVOID __stdcall GetBufferPointer() = 0; virtual DWORD __stdcall GetBufferSize() = 0; };

#define U(name) virtual HRESULT __stdcall name() = 0;
struct ID3DXEffect : IUnknown {
    virtual HRESULT __stdcall GetDesc(D3DXEFFECT_DESC*) = 0;
    virtual HRESULT __stdcall GetParameterDesc(D3DXHANDLE, D3DXPARAMETER_DESC*) = 0;
    virtual HRESULT __stdcall GetTechniqueDesc(D3DXHANDLE, D3DXTECHNIQUE_DESC*) = 0;
    virtual HRESULT __stdcall GetPassDesc(D3DXHANDLE, D3DXPASS_DESC*) = 0;
    U(GetFunctionDesc)
    virtual D3DXHANDLE __stdcall GetParameter(D3DXHANDLE, UINT) = 0;
    virtual D3DXHANDLE __stdcall GetParameterByName(D3DXHANDLE, LPCSTR) = 0;
    U(GetParameterBySemantic) U(GetParameterElement)
    virtual D3DXHANDLE __stdcall GetTechnique(UINT) = 0;
    virtual D3DXHANDLE __stdcall GetTechniqueByName(LPCSTR) = 0;
    virtual D3DXHANDLE __stdcall GetPass(D3DXHANDLE, UINT) = 0;
    virtual D3DXHANDLE __stdcall GetPassByName(D3DXHANDLE, LPCSTR) = 0;
    U(GetFunction) U(GetFunctionByName) U(GetAnnotation) U(GetAnnotationByName)
    virtual HRESULT __stdcall SetValue(D3DXHANDLE, LPCVOID, UINT) = 0;
    virtual HRESULT __stdcall GetValue(D3DXHANDLE, LPVOID, UINT) = 0;
    U(SetBool) U(GetBool) U(SetBoolArray) U(GetBoolArray) U(SetInt) U(GetInt) U(SetIntArray) U(GetIntArray)
    U(SetFloat) U(GetFloat) U(SetFloatArray) U(GetFloatArray) U(SetVector) U(GetVector) U(SetVectorArray) U(GetVectorArray)
    U(SetMatrix) U(GetMatrix) U(SetMatrixArray) U(GetMatrixArray) U(SetMatrixPointerArray) U(GetMatrixPointerArray)
    U(SetMatrixTranspose) U(GetMatrixTranspose) U(SetMatrixTransposeArray) U(GetMatrixTransposeArray)
    U(SetMatrixTransposePointerArray) U(GetMatrixTransposePointerArray)
    U(SetString) U(GetString)
    virtual HRESULT __stdcall SetTexture(D3DXHANDLE, IDirect3DBaseTexture9*) = 0;
    U(GetTexture) U(GetPixelShader) U(GetVertexShader) U(SetArrayRange)
    U(GetPool)
    virtual HRESULT __stdcall SetTechnique(D3DXHANDLE) = 0;
    U(GetCurrentTechnique)
    virtual HRESULT __stdcall ValidateTechnique(D3DXHANDLE) = 0;
    U(FindNextValidTechnique) U(IsParameterUsed)
    virtual HRESULT __stdcall Begin(UINT*, DWORD) = 0;
    virtual HRESULT __stdcall BeginPass(UINT) = 0;
    virtual HRESULT __stdcall CommitChanges() = 0;
    virtual HRESULT __stdcall EndPass() = 0;
    virtual HRESULT __stdcall End() = 0;
};
typedef HRESULT(__stdcall* CreateEffectFn)(IDirect3DDevice9*, LPCWSTR, const D3DXMACRO*, void*, LPCSTR, DWORD, void*, ID3DXEffect**, ID3DXBuffer**);
typedef HRESULT(__stdcall* GetSamplersFn)(const DWORD*, LPCSTR*, UINT*);
typedef UINT(__stdcall* ShaderSizeFn)(const DWORD*);
typedef HRESULT(__stdcall* DisassembleFn)(const DWORD*, BOOL, LPCSTR, ID3DXBuffer**);

static IDirect3D9* d3d; static IDirect3DDevice9* dev;
static CreateEffectFn createEffect; static ShaderSizeFn shaderSize; static DisassembleFn disassemble;
static std::string lastError;
static bool Fail(const char* what, HRESULT hr) { char b[200]; sprintf_s(b, "%s: %08lx", what, (unsigned long)hr); lastError = b; return false; }
#define CHECK(x) do { HRESULT hr_ = (x); if (FAILED(hr_)) { Fail(#x, hr_); return 0; } } while (0)
static std::string ModulePath(HMODULE m) { wchar_t w[1024]; GetModuleFileNameW(m, w, 1024); char u[3000]; WideCharToMultiByte(CP_UTF8, 0, w, -1, u, 3000, 0, 0); return u; }
#define API extern "C" __declspec(dllexport)

API const char* RefError() { return lastError.c_str(); }

API int RefInit(char* info, int cap) {
    wchar_t sys[MAX_PATH]; GetSystemDirectoryW(sys, MAX_PATH);
    HMODULE m = LoadLibraryW((std::wstring(sys) + L"\\d3d9.dll").c_str());
    HMODULE x = LoadLibraryW((std::wstring(sys) + L"\\D3DX9_43.dll").c_str());
    if (!m || !x) { lastError = "LoadLibrary"; return 0; }
    auto create = (IDirect3D9 * (__stdcall*)(UINT)) GetProcAddress(m, "Direct3DCreate9");
    createEffect = (CreateEffectFn)GetProcAddress(x, "D3DXCreateEffectFromFileExW");
    shaderSize = (ShaderSizeFn)GetProcAddress(x, "D3DXGetShaderSize");
    disassemble = (DisassembleFn)GetProcAddress(x, "D3DXDisassembleShader");
    if (!create || !createEffect || !shaderSize || !disassemble) { lastError = "GetProcAddress"; return 0; }
    d3d = create(D3D_SDK_VERSION);
    if (!d3d) { lastError = "Direct3DCreate9"; return 0; }
    HWND w = CreateWindowW(L"STATIC", L"ref", WS_POPUP, 0, 0, 16, 16, 0, 0, 0, 0); // never shown
    D3DPRESENT_PARAMETERS p = {}; p.Windowed = TRUE; p.SwapEffect = D3DSWAPEFFECT_DISCARD; p.BackBufferWidth = p.BackBufferHeight = 16; p.BackBufferFormat = D3DFMT_A8R8G8B8; p.hDeviceWindow = w;
    // PARITY_REFERENCE: Microsoft's reference rasterizer instead of the driver; slow, but the judge where the two sides differ.
    CHECK(d3d->CreateDevice(0, getenv("PARITY_REFERENCE") ? D3DDEVTYPE_REF : D3DDEVTYPE_HAL, w, D3DCREATE_HARDWARE_VERTEXPROCESSING | D3DCREATE_FPU_PRESERVE, &p, &dev));
    D3DADAPTER_IDENTIFIER9 a; d3d->GetAdapterIdentifier(0, 0, &a);
    MEMORY_BASIC_INFORMATION mi; void** vt = *(void***)dev; VirtualQuery(vt[81], &mi, sizeof mi); // DrawPrimitive's code (index 81)
    char dllVersion[64]; sprintf_s(dllVersion, "%u.%u.%u.%u", HIWORD(a.DriverVersion.HighPart), LOWORD(a.DriverVersion.HighPart), HIWORD(a.DriverVersion.LowPart), LOWORD(a.DriverVersion.LowPart));
    _snprintf_s(info, cap, _TRUNCATE, "d3d9 module: %s\ndevice code module: %s\nD3DX module: %s\nadapter: %s (vendor %04lx device %04lx, driver %s %s)",
        ModulePath(m).c_str(), ModulePath((HMODULE)mi.AllocationBase).c_str(), ModulePath(x).c_str(), a.Description, a.VendorId, a.DeviceId, a.Driver, dllVersion);
    return 1;
}

API ID3DXEffect* RefEffect(const wchar_t* path, DWORD flags) {
    D3DXMACRO macros[] = {{"MME_MIPMAP", "1"}, {0, 0}};
    ID3DXEffect* e = 0; ID3DXBuffer* err = 0;
    HRESULT hr = createEffect(dev, path, macros, 0, 0, flags, 0, &e, &err);
    if (FAILED(hr)) { Fail("D3DXCreateEffectFromFileExW", hr); if (err) lastError += std::string("\n") + (char*)err->GetBufferPointer(); e = 0; }
    if (err) err->Release();
    return e;
}

// One line per parameter: name|semantic|class|type|rows|columns|elements|flags|bytes
API int RefParams(ID3DXEffect* e, char* out, int cap) {
    D3DXEFFECT_DESC d; CHECK(e->GetDesc(&d));
    std::string s;
    for (UINT i = 0; i < d.Parameters; i++) {
        D3DXPARAMETER_DESC p; CHECK(e->GetParameterDesc(e->GetParameter(0, i), &p));
        char b[600]; sprintf_s(b, "%s|%s|%d|%d|%u|%u|%u|%lu|%u\n", p.Name, p.Semantic ? p.Semantic : "", p.Class, p.Type, p.Rows, p.Columns, p.Elements, p.Flags, p.Bytes);
        s += b;
    }
    if ((int)s.size() >= cap) { lastError = "cap"; return 0; }
    strcpy_s(out, cap, s.c_str()); return 1;
}
API int RefSet(ID3DXEffect* e, const char* name, const void* data, int bytes) { D3DXHANDLE h = e->GetParameterByName(0, name); if (!h) { lastError = name; return 0; } CHECK(e->SetValue(h, data, bytes)); return 1; }
API int RefGet(ID3DXEffect* e, const char* name, void* data, int bytes) { D3DXHANDLE h = e->GetParameterByName(0, name); if (!h) { lastError = name; return 0; } CHECK(e->GetValue(h, data, bytes)); return 1; }
API int RefSetTexture(ID3DXEffect* e, const char* name, IDirect3DBaseTexture9* t) { D3DXHANDLE h = e->GetParameterByName(0, name); if (!h) { lastError = name; return 0; } CHECK(e->SetTexture(h, t)); return 1; }

// Bytecode of a pass's shader and the names of its samplers ("register=name;").
API int RefShader(ID3DXEffect* e, const char* tech, const char* pass, int pixel, void* code, int cap, char* samplers, int scap) {
    D3DXHANDLE t = e->GetTechniqueByName(tech); D3DXHANDLE p = t ? e->GetPassByName(t, pass) : 0;
    if (!p) { lastError = "no pass"; return 0; }
    D3DXPASS_DESC d; CHECK(e->GetPassDesc(p, &d));
    const DWORD* f = pixel ? d.Ps : d.Vs;
    if (!f) { lastError = "no shader"; return 0; }
    int size = (int)shaderSize(f);
    if (size > cap) { lastError = "cap"; return 0; }
    memcpy(code, f, size);
    // The constant table, not D3DXGetShaderSamplers: that one lists the names alphabetically, not by register.
    std::string s; const DWORD* w = f + 1; const DWORD* end = f + size / 4;
    for (; w < end && (*w & 0xFFFF) == 0xFFFE; w += 1 + ((*w >> 16) & 0x7FFF)) {
        if (w[1] != MAKEFOURCC('C', 'T', 'A', 'B')) continue;
        const char* base = (const char*)(w + 2); const DWORD* table = w + 2; // Size, Creator, Version, Constants, ConstantInfo, ...
        for (DWORD i = 0; i < table[3]; i++) {
            const char* info = base + table[4] + i * 20; // Name, RegisterSet, RegisterIndex, RegisterCount, Reserved, TypeInfo, DefaultValue
            const WORD* r = (const WORD*)(info + 4); if (r[0] == 3) s += std::to_string(r[1]) + "=" + (base + *(const DWORD*)info) + ";";
        }
    }
    strcpy_s(samplers, scap, s.c_str());
    return size;
}
API int RefDisassemble(const DWORD* code, char* out, int cap) { ID3DXBuffer* b = 0; CHECK(disassemble(code, FALSE, 0, &b)); strncpy_s(out, cap, (char*)b->GetBufferPointer(), _TRUNCATE); b->Release(); return 1; }

static int Block(D3DFORMAT f) {
    switch (f) { case D3DFMT_A8: case D3DFMT_L8: return 1; case D3DFMT_A8L8: case D3DFMT_R16F: return 2; case D3DFMT_A8R8G8B8: case D3DFMT_X8R8G8B8: case D3DFMT_A8B8G8R8: case D3DFMT_R32F: case D3DFMT_G16R16F: return 4;
    case D3DFMT_A16B16G16R16F: case D3DFMT_G32R32F: return 8; case D3DFMT_A32B32G32R32F: return 16; default: return 0; }
}
API IDirect3DTexture9* RefTexture(int w, int h, int format, int levels, const uint8_t* data) { // levels one after the other, tight rows
    IDirect3DTexture9* t = 0; int b = Block((D3DFORMAT)format); if (!b) { lastError = "format"; return 0; }
    CHECK(dev->CreateTexture(w, h, levels, 0, (D3DFORMAT)format, D3DPOOL_MANAGED, &t, 0));
    for (int l = 0; l < levels; l++) {
        int lw = max(1, w >> l), lh = max(1, h >> l); D3DLOCKED_RECT r; CHECK(t->LockRect(l, &r, 0, 0));
        for (int y = 0; y < lh; y++, data += lw * b) memcpy((char*)r.pBits + y * r.Pitch, data, lw * b);
        t->UnlockRect(l);
    }
    return t;
}
API int RefReadTexture(IDirect3DTexture9* t, uint8_t* out) { // what D3D9 really holds
    for (DWORD l = 0; l < t->GetLevelCount(); l++) {
        D3DSURFACE_DESC d; t->GetLevelDesc(l, &d); int b = Block(d.Format); D3DLOCKED_RECT r; CHECK(t->LockRect(l, &r, 0, D3DLOCK_READONLY));
        for (UINT y = 0; y < d.Height; y++, out += d.Width * b) memcpy(out, (char*)r.pBits + y * r.Pitch, d.Width * b);
        t->UnlockRect(l);
    }
    return 1;
}
API IDirect3DTexture9* RefTarget(int w, int h, int format) { IDirect3DTexture9* t = 0; CHECK(dev->CreateTexture(w, h, 1, D3DUSAGE_RENDERTARGET, (D3DFORMAT)format, D3DPOOL_DEFAULT, &t, 0)); return t; }
API IDirect3DSurface9* RefDepth(int w, int h) { IDirect3DSurface9* s = 0; CHECK(dev->CreateDepthStencilSurface(w, h, D3DFMT_D24S8, D3DMULTISAMPLE_NONE, 0, FALSE, &s, 0)); return s; }
API void RefRelease(IUnknown* u) { if (u) u->Release(); }
API int RefFill(IDirect3DTexture9* target, const uint8_t* data) { // sets the contents of a target
    D3DSURFACE_DESC d; target->GetLevelDesc(0, &d); int b = Block(d.Format); IDirect3DSurface9 *m = 0, *s = 0;
    CHECK(dev->CreateOffscreenPlainSurface(d.Width, d.Height, d.Format, D3DPOOL_SYSTEMMEM, &m, 0)); D3DLOCKED_RECT r; CHECK(m->LockRect(&r, 0, 0));
    for (UINT y = 0; y < d.Height; y++) memcpy((char*)r.pBits + y * r.Pitch, data + y * d.Width * b, d.Width * b);
    m->UnlockRect(); target->GetSurfaceLevel(0, &s); HRESULT hr = dev->UpdateSurface(m, 0, s, 0); m->Release(); s->Release(); CHECK(hr); return 1;
}
API int RefRead(IDirect3DTexture9* target, uint8_t* out) {
    D3DSURFACE_DESC d; target->GetLevelDesc(0, &d); int b = Block(d.Format); IDirect3DSurface9 *m = 0, *s = 0;
    IDirect3DTexture9* plain = 0;
    if (getenv("PARITY_REFERENCE")) { CHECK(dev->CreateTexture(d.Width, d.Height, 1, 0, d.Format, D3DPOOL_SYSTEMMEM, &plain, 0)); plain->GetSurfaceLevel(0, &m); plain->Release(); } // it has no such surface of floats
    else CHECK(dev->CreateOffscreenPlainSurface(d.Width, d.Height, d.Format, D3DPOOL_SYSTEMMEM, &m, 0));
    target->GetSurfaceLevel(0, &s);
    HRESULT hr = dev->GetRenderTargetData(s, m); s->Release(); CHECK(hr); D3DLOCKED_RECT r; CHECK(m->LockRect(&r, 0, D3DLOCK_READONLY));
    for (UINT y = 0; y < d.Height; y++) memcpy(out + y * d.Width * b, (char*)r.pBits + y * r.Pitch, d.Width * b);
    m->UnlockRect(); m->Release(); return 1;
}

static int g_repeat = 0; static double g_ms = 0;
API void RefRepeat(int n) { g_repeat = n; }
API double RefMs() { return g_ms; }
static const float Sentinel = 98765.25f;
API int RefTargets(IDirect3DTexture9** t, int n, IDirect3DSurface9* depth, int vx, int vy, int vw, int vh) {
    CHECK(dev->SetDepthStencilSurface(0));
    for (int i = 0; i < 4; i++) {
        IDirect3DSurface9* s = 0; if (i < n) t[i]->GetSurfaceLevel(0, &s);
        if (i == 0 && !s) { lastError = "target 0"; return 0; }
        CHECK(dev->SetRenderTarget(i, s)); if (s) s->Release();
    }
    CHECK(dev->SetDepthStencilSurface(depth));
    D3DVIEWPORT9 v = {(DWORD)vx, (DWORD)vy, (DWORD)vw, (DWORD)vh, 0, 1}; CHECK(dev->SetViewport(&v)); return 1;
}
API int RefClear(int flags, unsigned color, float z, int stencil) { CHECK(dev->Clear(0, 0, flags, color, z, stencil)); return 1; }

// states: pairs of D3DRENDERSTATETYPE and value, applied before BeginPass. After BeginPass, "states" receives what the
// device holds, "vs"/"ps" the constant registers (Sentinel where the effect wrote nothing), "samplers" 16 x 10 values,
// "wholes" the 16 x 4 whole registers of the pixel shader.
API int RefDraw(ID3DXEffect* e, const char* tech, const char* pass, DWORD* states, int stateCount,
    const void* vertices, int vertexCount, int stride, const D3DVERTEXELEMENT9* elements, const uint16_t* indices, int start, int primitives, int topology,
    float* vs, float* ps, DWORD* samplers, int* wholes) {
    static const D3DSAMPLERSTATETYPE kinds[10] = {D3DSAMP_ADDRESSU, D3DSAMP_ADDRESSV, D3DSAMP_ADDRESSW, D3DSAMP_BORDERCOLOR, D3DSAMP_MAGFILTER, D3DSAMP_MINFILTER, D3DSAMP_MIPFILTER, D3DSAMP_MIPMAPLODBIAS, D3DSAMP_MAXMIPLEVEL, D3DSAMP_MAXANISOTROPY};
    static const DWORD first[10] = {1, 1, 1, 0, 1, 1, 0, 0, 0, 1};
    for (int s = 0; s < 16; s++) { dev->SetTexture(s, 0); for (int k = 0; k < 10; k++) dev->SetSamplerState(s, kinds[k], first[k]); dev->SetSamplerState(s, D3DSAMP_SRGBTEXTURE, 0); }
    for (int i = 0; i < stateCount; i++) CHECK(dev->SetRenderState((D3DRENDERSTATETYPE)states[i * 2], states[i * 2 + 1]));
    float fill[256 * 4]; for (float& f : fill) f = Sentinel;
    CHECK(dev->SetVertexShaderConstantF(0, fill, 256)); CHECK(dev->SetPixelShaderConstantF(0, fill, 224));
    int counts[64] = {}; dev->SetVertexShaderConstantI(0, counts, 16); dev->SetPixelShaderConstantI(0, counts, 16);
    D3DXHANDLE t = e->GetTechniqueByName(tech); if (!t) { lastError = "technique"; return 0; }
    CHECK(e->ValidateTechnique(t)); CHECK(e->SetTechnique(t));
    D3DXTECHNIQUE_DESC td; CHECK(e->GetTechniqueDesc(t, &td)); int index = -1;
    for (UINT i = 0; i < td.Passes; i++) { D3DXPASS_DESC pd; e->GetPassDesc(e->GetPass(t, i), &pd); if (!strcmp(pd.Name, pass)) index = i; }
    if (index < 0) { lastError = "pass"; return 0; }
    CHECK(dev->BeginScene()); UINT n;
    IDirect3DVertexDeclaration9* decl = 0; CHECK(dev->CreateVertexDeclaration(elements, &decl)); CHECK(dev->SetVertexDeclaration(decl));
    CHECK(e->Begin(&n, 0)); CHECK(e->BeginPass(index));
    for (int i = 0; i < stateCount; i++) dev->GetRenderState((D3DRENDERSTATETYPE)states[i * 2], &states[i * 2 + 1]);
    if (vs) dev->GetVertexShaderConstantF(0, vs, 256);
    if (ps) dev->GetPixelShaderConstantF(0, ps, 224);
    if (samplers) for (int s = 0; s < 16; s++) for (int k = 0; k < 10; k++) dev->GetSamplerState(s, kinds[k], &samplers[s * 10 + k]);
    // A loop with a count that makes no sense would stop the GPU, for everybody.
    for (int stage = 0; stage < 2; stage++) {
        if (stage == 0) dev->GetVertexShaderConstantI(0, counts, 16); else dev->GetPixelShaderConstantI(0, counts, 16);
        for (int i = 0; i < 16; i++) if (counts[i * 4] < 0 || counts[i * 4] > 255) { lastError = "loop count in i" + std::to_string(i) + ":"; for (int c : counts) lastError += " " + std::to_string(c); e->EndPass(); e->End(); decl->Release(); dev->EndScene(); return 0; }
    }
    if (wholes) memcpy(wholes, counts, sizeof counts);
    if (g_repeat > 0) {
        static IDirect3DQuery9 *a = 0, *b = 0, *f = 0, *j = 0;
        if (!a) { CHECK(dev->CreateQuery(D3DQUERYTYPE_TIMESTAMP, &a)); CHECK(dev->CreateQuery(D3DQUERYTYPE_TIMESTAMP, &b)); CHECK(dev->CreateQuery(D3DQUERYTYPE_TIMESTAMPFREQ, &f)); CHECK(dev->CreateQuery(D3DQUERYTYPE_TIMESTAMPDISJOINT, &j)); }
        j->Issue(D3DISSUE_BEGIN); f->Issue(D3DISSUE_END); a->Issue(D3DISSUE_END);
        for (int i = 0; i < g_repeat; i++) { if (indices) dev->DrawIndexedPrimitiveUP((D3DPRIMITIVETYPE)topology, 0, vertexCount, primitives, indices + start, D3DFMT_INDEX16, vertices, stride); else dev->DrawPrimitiveUP((D3DPRIMITIVETYPE)topology, primitives, vertices, stride); }
        b->Issue(D3DISSUE_END); j->Issue(D3DISSUE_END); UINT64 x = 0, y = 0, z = 0; BOOL bad = 0;
        while (a->GetData(&x, 8, D3DGETDATA_FLUSH) == S_FALSE); while (b->GetData(&y, 8, D3DGETDATA_FLUSH) == S_FALSE); while (f->GetData(&z, 8, D3DGETDATA_FLUSH) == S_FALSE); while (j->GetData(&bad, 4, D3DGETDATA_FLUSH) == S_FALSE);
        g_ms = bad ? -1 : (double)(y - x) * 1000 / z / g_repeat;
    }
    else if (indices) CHECK(dev->DrawIndexedPrimitiveUP((D3DPRIMITIVETYPE)topology, 0, vertexCount, primitives, indices + start, D3DFMT_INDEX16, vertices, stride));
    else CHECK(dev->DrawPrimitiveUP((D3DPRIMITIVETYPE)topology, primitives, vertices, stride));
    CHECK(e->EndPass()); CHECK(e->End()); decl->Release(); CHECK(dev->EndScene());
    return 1;
}
BOOL WINAPI DllMain(HINSTANCE, DWORD, LPVOID) { return TRUE; }

/// The bytes the device holds for a pass's shader after BeginPass (what the recorder hashed in MMD).
API int RefDeviceCode(ID3DXEffect* e, const char* tech, const char* pass, int pixel, void* code, int cap) {
    D3DXHANDLE t = e->GetTechniqueByName(tech); if (!t) { lastError = "no technique"; return 0; }
    CHECK(e->SetTechnique(t)); UINT n = 0; CHECK(e->Begin(&n, 0)); int size = 0;
    for (UINT i = 0; i < n; i++) {
        D3DXPASS_DESC d; e->GetPassDesc(e->GetPass(t, i), &d); if (strcmp(d.Name, pass)) continue;
        e->BeginPass(i); UINT s = cap;
        if (pixel) { IDirect3DPixelShader9* p = 0; dev->GetPixelShader(&p); if (p) { p->GetFunction(0, &s); if ((int)s <= cap) { p->GetFunction(code, &s); size = s; } p->Release(); } }
        else { IDirect3DVertexShader9* p = 0; dev->GetVertexShader(&p); if (p) { p->GetFunction(0, &s); if ((int)s <= cap) { p->GetFunction(code, &s); size = s; } p->Release(); } }
        e->EndPass();
    }
    e->End(); if (!size) lastError = "no code"; return size;
}

/// A texture file as D3DX9 (MME's loader) reads it: level 0 as A32B32G32R32F. Returns the file's own format.
typedef HRESULT(WINAPI* LoadTexFn)(IDirect3DDevice9*, LPCWSTR, UINT, UINT, UINT, DWORD, D3DFORMAT, D3DPOOL, DWORD, DWORD, D3DCOLOR, void*, PALETTEENTRY*, IDirect3DTexture9**);
API int RefLoadFile(const wchar_t* path, int* w, int* h, int* levels, int* format, float* out, int floats) {
    LoadTexFn load = (LoadTexFn)GetProcAddress(GetModuleHandleW(L"D3DX9_43.dll"), "D3DXCreateTextureFromFileExW"); IDirect3DTexture9* t = 0;
    CHECK(load(dev, path, (UINT)-1, (UINT)-1, 0, 0, D3DFMT_UNKNOWN, D3DPOOL_MANAGED, (DWORD)-1, (DWORD)-1, 0, 0, 0, &t));
    D3DSURFACE_DESC d; t->GetLevelDesc(0, &d); *w = d.Width; *h = d.Height; *format = d.Format; *levels = t->GetLevelCount();
    if (d.Format == D3DFMT_A32B32G32R32F && (int)(d.Width * d.Height * 4) <= floats) {
        D3DLOCKED_RECT r; CHECK(t->LockRect(0, &r, 0, D3DLOCK_READONLY)); for (UINT y = 0; y < d.Height; y++) memcpy(out + y * d.Width * 4, (char*)r.pBits + y * r.Pitch, d.Width * 16); t->UnlockRect(0);
    }
    t->Release(); return 1;
}
