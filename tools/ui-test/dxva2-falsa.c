/* dxva2.dll falsa: monitores DDC/CI simulados, para testar o programa publicado
 * sem monitor de verdade. Fica ao lado do exe, só na máquina de teste.
 *   DDC_MS    quanto cada escrita demora (padrão 60)
 *   DDC_LOG   arquivo que recebe "ms brilho[n]=valor" */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

typedef struct { HANDLE h; WCHAR nome[128]; } FISICO;
#define EXPORTA __declspec(dllexport) BOOL WINAPI
static DWORD g_brilho[16], g_contraste[16];
static volatile LONG g_iniciado;
static CRITICAL_SECTION g_cs;

BOOL WINAPI DllMain(HINSTANCE h, DWORD motivo, LPVOID r)
{
    (void)h; (void)r;
    if (motivo == DLL_PROCESS_ATTACH) {
        InitializeCriticalSection(&g_cs);
        for (int i = 0; i < 16; i++) g_brilho[i] = g_contraste[i] = 50;
    }
    return TRUE;
}
static int Num(const char *nome, int padrao) { char v[32]; return GetEnvironmentVariableA(nome, v, sizeof v) ? atoi(v) : padrao; }
static int Indice(HMONITOR m)
{
    MONITORINFOEXA mi; mi.cbSize = sizeof mi;
    if (!GetMonitorInfoA(m, (MONITORINFO *)&mi)) return 0;
    const char *d = strstr(mi.szDevice, "DISPLAY");
    return d ? atoi(d + 7) & 15 : 0;
}
static void Anota(const char *o, int i, DWORD v)
{
    char caminho[MAX_PATH];
    if (!GetEnvironmentVariableA("DDC_LOG", caminho, sizeof caminho)) return;
    EnterCriticalSection(&g_cs);
    FILE *f = fopen(caminho, "a");
    if (f) { fprintf(f, "%lu %s[%d]=%lu\n", GetTickCount(), o, i, v); fclose(f); }
    LeaveCriticalSection(&g_cs);
}
#define N(h) ((int)(INT_PTR)(h) - 100)
EXPORTA GetNumberOfPhysicalMonitorsFromHMONITOR(HMONITOR m, DWORD *n) { (void)m; *n = 1; return TRUE; }
EXPORTA GetPhysicalMonitorsFromHMONITOR(HMONITOR m, DWORD n, FISICO *p)
{
    (void)n; int i = Indice(m);
    p[0].h = (HANDLE)(INT_PTR)(100 + i);
    wsprintfW(p[0].nome, L"Monitor simulado %d", i);
    return TRUE;
}
EXPORTA DestroyPhysicalMonitor(HANDLE h) { (void)h; return TRUE; }
EXPORTA GetMonitorBrightness(HANDLE h, DWORD *a, DWORD *b, DWORD *c) { Sleep(40); *a = 0; *b = g_brilho[N(h)]; *c = 100; return TRUE; }
EXPORTA GetMonitorContrast(HANDLE h, DWORD *a, DWORD *b, DWORD *c) { Sleep(40); *a = 0; *b = g_contraste[N(h)]; *c = 100; return TRUE; }
EXPORTA SetMonitorBrightness(HANDLE h, DWORD v) { Sleep(Num("DDC_MS", 60)); g_brilho[N(h)] = v; Anota("brilho", N(h), v); return TRUE; }
EXPORTA SetMonitorContrast(HANDLE h, DWORD v) { Sleep(Num("DDC_MS", 60)); g_contraste[N(h)] = v; Anota("contraste", N(h), v); return TRUE; }
EXPORTA SetVCPFeature(HANDLE h, BYTE c, DWORD v) { return c == 0x10 ? SetMonitorBrightness(h, v) : TRUE; }
EXPORTA GetVCPFeatureAndVCPFeatureReply(HANDLE h, BYTE c, int *t, DWORD *a, DWORD *m)
{
    if (c != 0x10) return FALSE;
    if (t) *t = 0;
    *a = g_brilho[N(h)]; if (m) *m = 100; return TRUE;
}
EXPORTA GetCapabilitiesStringLength(HANDLE h, DWORD *n) { (void)h; *n = 0; return FALSE; }
EXPORTA CapabilitiesRequestAndCapabilitiesReply(HANDLE h, char *s, DWORD n) { (void)h; (void)s; (void)n; return FALSE; }
