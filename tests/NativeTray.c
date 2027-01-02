#define UNICODE
#define _WIN32_WINNT 0x0601
#include <windows.h>
#include <shellapi.h>
#include <psapi.h>
#include <stdio.h>
static int calls;
static void CALLBACK focus(HWINEVENTHOOK h,DWORD e,HWND w,LONG a,LONG b,DWORD t,DWORD ms){
    DWORD pid; if(GetWindowThreadProcessId(w,&pid))calls++;
}
static SIZE_T bytes(void){
    PROCESS_MEMORY_COUNTERS_EX p={0};
    return GetProcessMemoryInfo(GetCurrentProcess(),(PROCESS_MEMORY_COUNTERS*)&p,sizeof p)?p.PrivateUsage:0;
}
__declspec(dllexport) int measure(void){
    if(GetModuleHandle(L"clr.dll")||GetModuleHandle(L"coreclr.dll"))return 1;
    SIZE_T start=bytes();
    WNDCLASS wc={0};wc.lpfnWndProc=DefWindowProc;wc.hInstance=GetModuleHandle(NULL);wc.lpszClassName=L"WhereErrorLab";
    if(!RegisterClass(&wc))return 2;
    NOTIFYICONDATA n={0};n.cbSize=sizeof n;n.uID=1;
    n.hWnd=CreateWindow(wc.lpszClassName,L"",0,0,0,0,0,HWND_MESSAGE,NULL,wc.hInstance,NULL);
    n.uFlags=NIF_ICON|NIF_STATE|NIF_MESSAGE;n.dwState=n.dwStateMask=NIS_HIDDEN;n.hIcon=LoadIcon(NULL,IDI_APPLICATION);n.uCallbackMessage=WM_APP;
    HWINEVENTHOOK h=SetWinEventHook(EVENT_SYSTEM_FOREGROUND,EVENT_SYSTEM_FOREGROUND,NULL,focus,0,0,WINEVENT_OUTOFCONTEXT);
    int ok=n.hWnd && h && Shell_NotifyIcon(NIM_ADD,&n);
    MSG msg;
    for(int i=0;i<50;i++){
        PostMessage(n.hWnd,WM_APP,1,WM_MOUSEMOVE);
        while(PeekMessage(&msg,NULL,0,0,PM_REMOVE)){TranslateMessage(&msg);DispatchMessage(&msg);}
        Sleep(10);
    }
    printf("Native icon/hook=%d private delta=%lld KiB focus events=%d\n",ok,((long long)bytes()-start)/1024,calls);
    Shell_NotifyIcon(NIM_DELETE,&n);UnhookWinEvent(h);DestroyWindow(n.hWnd);UnregisterClass(wc.lpszClassName,wc.hInstance);
    return ok?0:3;
}
