// Programa de prueba que vive junto al reloj: su ventana nace escondida, y abrirlo otra vez no hace nada.
#include <windows.h>
#pragma comment(lib, "user32.lib")
#pragma comment(lib, "gdi32.lib")

int main()
{
    CreateMutexA(nullptr, TRUE, "AxentraEscondida");
    if (GetLastError() == ERROR_ALREADY_EXISTS) return 0;
    WNDCLASSA kind{};
    kind.lpfnWndProc = DefWindowProcA;
    kind.lpszClassName = "Escondida";
    kind.hbrBackground = (HBRUSH)GetStockObject(WHITE_BRUSH);
    RegisterClassA(&kind);
    CreateWindowExA(0, "Escondida", "Ventana escondida", WS_OVERLAPPEDWINDOW, 200, 200, 500, 300, nullptr, nullptr, nullptr, nullptr);
    CreateWindowExA(0, "Escondida", "Ayudante", WS_POPUP, 0, 0, 900, 900, nullptr, nullptr, nullptr, nullptr); // esta no hay que sacarla
    MSG message;
    while (GetMessageA(&message, nullptr, 0, 0) > 0) { TranslateMessage(&message); DispatchMessageA(&message); }
}
