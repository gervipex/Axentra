// Juego de prueba: llena la pantalla con DirectX 11 a un ritmo fijo y apunta cuántas imágenes por segundo ha presentado.
// Uso: juego.exe <FPS> <segundos> <archivo del resultado>
#include <algorithm>
#include <windows.h>
#include <d3d11.h>
#include <dxgi1_3.h>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <thread>
#pragma comment(lib, "d3d11.lib")
#pragma comment(lib, "dxgi.lib")
#pragma comment(lib, "user32.lib")

int main(int count, char** arguments)
{
    using clock = std::chrono::steady_clock;
    if (count < 4) return 1;
    const double wanted = atof(arguments[1]), seconds = atof(arguments[2]);
    WNDCLASSA kind{};
    kind.lpfnWndProc = DefWindowProcA;
    kind.lpszClassName = "Juego";
    RegisterClassA(&kind);
    const int width = GetSystemMetrics(SM_CXSCREEN), height = GetSystemMetrics(SM_CYSCREEN);
    HWND window = CreateWindowExA(0, "Juego", "Juego de prueba", WS_POPUP | WS_VISIBLE, 0, 0, width, height, nullptr, nullptr, nullptr, nullptr);
    DXGI_SWAP_CHAIN_DESC chain{};
    chain.BufferCount = 2;
    chain.BufferDesc.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    chain.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    chain.OutputWindow = window;
    chain.SampleDesc.Count = 1;
    chain.Windowed = TRUE;
    chain.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
    IDXGISwapChain* swap; ID3D11Device* device; ID3D11DeviceContext* context;
    auto create = [&](D3D_DRIVER_TYPE type) { return D3D11CreateDeviceAndSwapChain(nullptr, type, nullptr, 0, nullptr, 0, D3D11_SDK_VERSION, &chain, &swap, &device, nullptr, &context); };
    if (FAILED(create(D3D_DRIVER_TYPE_HARDWARE)) && FAILED(create(D3D_DRIVER_TYPE_WARP))) return 2;
    SetForegroundWindow(window);
    const auto start = clock::now();
    int frames = 0;
    const auto step = std::chrono::duration_cast<clock::duration>(std::chrono::duration<double>(1 / wanted));
    auto next = start;
    for (double now = 0; now < seconds; now = std::chrono::duration<double>(clock::now() - start).count())
    {
        MSG message;
        while (PeekMessageA(&message, nullptr, 0, 0, PM_REMOVE)) { TranslateMessage(&message); DispatchMessageA(&message); }
        ID3D11Texture2D* image; ID3D11RenderTargetView* target;
        swap->GetBuffer(0, IID_PPV_ARGS(&image));
        device->CreateRenderTargetView(image, nullptr, &target);
        const float color[] = { 0.35f + 0.1f * (float)std::sin(now), 0.45f, 0.4f, 1 };
        context->ClearRenderTargetView(target, color);
        target->Release();
        image->Release();
        swap->Present(0, 0);
        ++frames;
        // Si el PC se atasca no recupera de golpe lo perdido: el ritmo sigue siendo el pedido.
        next = (std::max)(next + step, clock::now());
        std::this_thread::sleep_until(next);
    }
    if (FILE* file = fopen(arguments[3], "w")) { fprintf(file, "%.1f", frames / std::chrono::duration<double>(clock::now() - start).count()); fclose(file); }
    return 0;
}
