// Programa de prueba que vive junto al reloj: su ventana nace escondida, y solo la saca un clic en su icono. Con el botón derecho sale su menú.
#include <stdio.h>
#include <string.h>
#include <windows.h>
#include <shellapi.h>
#pragma comment(lib, "user32.lib")
#pragma comment(lib, "gdi32.lib")
#pragma comment(lib, "shell32.lib")

static HWND hidden;
static bool twice; // solo hace caso al doble clic

LRESULT CALLBACK Handle(HWND window, UINT message, WPARAM a, LPARAM b)
{
    if (message == WM_APP && LOWORD(b) != WM_MOUSEMOVE) // para ver qué manda Windows
    {
        char name[MAX_PATH]; GetTempPathA(MAX_PATH, name); strcat_s(name, "escondida.txt");
        FILE* file; if (!fopen_s(&file, name, "a")) { fprintf(file, "%x@%lu ", LOWORD(b), GetTickCount() % 100000); fclose(file); }
    }
    if (message == WM_APP && LOWORD(b) == (twice ? WM_LBUTTONDBLCLK : WM_LBUTTONUP)) { ShowWindow(hidden, SW_SHOW); SetForegroundWindow(hidden); }
    if (message == WM_APP && LOWORD(b) == WM_RBUTTONUP)
    {
        HMENU menu = CreatePopupMenu();
        AppendMenuA(menu, MF_STRING, 1, "Cerrar el programa escondido");
        POINT mouse;
        GetCursorPos(&mouse);
        SetForegroundWindow(hidden);
        TrackPopupMenu(menu, TPM_LEFTALIGN, mouse.x, mouse.y, 0, hidden, nullptr);
        DestroyMenu(menu);
    }
    return DefWindowProcA(window, message, a, b);
}

int main(int count, char**)
{
    twice = count > 1;
    CreateMutexA(nullptr, TRUE, "AxentraEscondida");
    if (GetLastError() == ERROR_ALREADY_EXISTS) return 0;
    WNDCLASSA kind{};
    kind.lpfnWndProc = Handle;
    kind.lpszClassName = "Escondida";
    kind.hbrBackground = (HBRUSH)GetStockObject(WHITE_BRUSH);
    RegisterClassA(&kind);
    hidden = CreateWindowExA(0, "Escondida", "Ventana escondida", WS_OVERLAPPEDWINDOW, 200, 200, 500, 300, nullptr, nullptr, nullptr, nullptr);
    // Como muchos programas, pone el icono desde una ventana que solo recibe mensajes.
    HWND owner = CreateWindowExA(0, "Escondida", "", 0, 0, 0, 0, 0, HWND_MESSAGE, nullptr, nullptr, nullptr);
    NOTIFYICONDATAA icon{ sizeof(icon) };
    icon.hWnd = owner;
    icon.uID = 7;
    icon.uFlags = NIF_ICON | NIF_TIP | NIF_MESSAGE;
    icon.uCallbackMessage = WM_APP;
    icon.hIcon = LoadIconA(nullptr, (LPCSTR)IDI_INFORMATION);
    lstrcpyA(icon.szTip, "Programa escondido");
    Shell_NotifyIconA(NIM_ADD, &icon);
    MSG message;
    while (GetMessageA(&message, nullptr, 0, 0) > 0) { TranslateMessage(&message); DispatchMessageA(&message); }
}
