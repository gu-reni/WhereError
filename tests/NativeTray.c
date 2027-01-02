#define UNICODE
#define _WIN32_WINNT 0x0601
#include <windows.h>
#include <shellapi.h>
#include <psapi.h>
#include <stdio.h>
#include <wct.h>
#include <stdint.h>
#include <string.h>

// Isolated protocol loopback; no production endpoint or foreground history.
static int probe(void){
    WCHAR name[128];
    swprintf(name,128,L"\\\\.\\pipe\\WhereError.Lab.%lu.%llu",GetCurrentProcessId(),GetTickCount64());
    HANDLE s=CreateNamedPipe(name,PIPE_ACCESS_OUTBOUND|FILE_FLAG_FIRST_PIPE_INSTANCE,
        PIPE_TYPE_BYTE|PIPE_REJECT_REMOTE_CLIENTS,1,64,64,1000,NULL);
    if(s==INVALID_HANDLE_VALUE)return 0;
    HANDLE c=CreateFile(name,GENERIC_READ,0,NULL,OPEN_EXISTING,SECURITY_SQOS_PRESENT|SECURITY_ANONYMOUS,NULL);
    int ok=0;
    if(c!=INVALID_HANDLE_VALUE){
        DWORD pid=0,w=0,r=0;
        FILETIME ft;GetSystemTimeAsFileTime(&ft);
        uint64_t ticks=(((uint64_t)ft.dwHighDateTime<<32)|ft.dwLowDateTime)+504911232000000000ULL;
        GetWindowThreadProcessId(GetForegroundWindow(),&pid);
        BYTE msg[12],received[12];memcpy(msg,&pid,4);memcpy(msg+4,&ticks,8);
        ok=WriteFile(s,msg,12,&w,NULL)&&w==12&&ReadFile(c,received,12,&r,NULL)&&r==12&&!memcmp(msg,received,12);
        CloseHandle(c);
    }
    DisconnectNamedPipe(s);CloseHandle(s);return ok;
}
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
    HMENU menu=CreatePopupMenu();
    ok=ok&&menu&&AppendMenu(menu,MF_STRING,1,L"WhereError")&&AppendMenu(menu,MF_STRING,2,L"Exit");
    DWORD before,after;GetProcessHandleCount(GetCurrentProcess(),&before);
    for(int i=0;i<100;i++)if(!probe()){ok=0;break;}
    GetProcessHandleCount(GetCurrentProcess(),&after);
    HWCT session=OpenThreadWaitChainSession(0,NULL);
    if(session)CloseThreadWaitChainSession(session);
    printf("Pipe handles %lu -> %lu WCT session=%d GUI=%lu\n",before,after,session!=NULL,GetGuiResources(GetCurrentProcess(),GR_USEROBJECTS));
    DestroyMenu(menu);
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
