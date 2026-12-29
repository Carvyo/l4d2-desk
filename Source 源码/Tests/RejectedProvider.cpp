// Verification-only fixture. Returns the normal Windows D3D9 factory; the
// renderer must detect that no Vulkan device was created and stop.
#include <d3d9.h>
#pragma comment(linker,"/export:Direct3DCreate9=ControlFactory")
extern "C" IDirect3D9* WINAPI ControlFactory(UINT n){ return Direct3DCreate9(n); }
