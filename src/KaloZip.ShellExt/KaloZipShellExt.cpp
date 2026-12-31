#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <shellapi.h>
#include <strsafe.h>
#include <vector>
#include <string>

#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "shlwapi.lib")
#pragma comment(lib, "shell32.lib")
#pragma comment(lib, "user32.lib")
#pragma comment(lib, "advapi32.lib")

// {B6D4E5B2-7D3A-4C9E-9A51-6E8F2C1D4A77}
static const CLSID CLSID_KaloZipDropHandler =
    { 0xb6d4e5b2, 0x7d3a, 0x4c9e, { 0x9a, 0x51, 0x6e, 0x8f, 0x2c, 0x1d, 0x4a, 0x77 } };

static HMODULE g_hModule = nullptr;
static LONG g_dllRefCount = 0;

static bool IsSupportedArchive(const std::wstring& path)
{
    static const wchar_t* const kExts[] = {
        L".zip", L".zipx", L".7z", L".rar", L".tar",
        L".gz", L".tgz", L".bz2", L".tbz", L".tbz2",
        L".xz", L".txz", L".cab", L".iso", L".udf",
        L".wim", L".arj", L".lzh", L".lha", L".001",
    };

    const wchar_t* ext = PathFindExtensionW(path.c_str());
    if (!ext || !*ext)
        return false;

    for (const wchar_t* e : kExts)
    {
        if (lstrcmpiW(ext, e) == 0)
            return true;
    }
    return false;
}

static std::wstring GetAppExePath()
{
    // Prefer the registered AppExePath so staged DLLs in %LocalAppData%\KaloZip\shellext\<ver>\
    // always locate the active KaloZip.App.exe (even when run from a portable/USB folder).
    wchar_t regPath[MAX_PATH] = {};
    DWORD size = sizeof(regPath);
    if (RegGetValueW(
            HKEY_CURRENT_USER,
            L"Software\\Classes\\CLSID\\{B6D4E5B2-7D3A-4C9E-9A51-6E8F2C1D4A77}",
            L"AppExePath",
            RRF_RT_REG_SZ,
            nullptr,
            regPath,
            &size) == ERROR_SUCCESS &&
        regPath[0] != L'\0' &&
        PathFileExistsW(regPath))
    {
        return regPath;
    }

    // Fallback: sibling KaloZip.App.exe in the same folder as this DLL.
    wchar_t modulePath[MAX_PATH] = {};
    GetModuleFileNameW(g_hModule, modulePath, MAX_PATH);
    PathRemoveFileSpecW(modulePath);
    PathAppendW(modulePath, L"KaloZip.App.exe");
    return modulePath;
}

static std::wstring GetArchiveStem(const std::wstring& path)
{
    const wchar_t* fileName = PathFindFileNameW(path.c_str());
    std::wstring stem = fileName ? fileName : L"Extracted";

    // Handle compound tarballs first.
    const wchar_t* kCompound[] = { L".tar.gz", L".tar.bz2", L".tar.xz" };
    for (const wchar_t* suffix : kCompound)
    {
        size_t slen = wcslen(suffix);
        if (stem.size() > slen && lstrcmpiW(stem.c_str() + stem.size() - slen, suffix) == 0)
        {
            return stem.substr(0, stem.size() - slen);
        }
    }

    size_t dot = stem.find_last_of(L'.');
    if (dot != std::wstring::npos && dot > 0)
    {
        return stem.substr(0, dot);
    }
    return stem;
}

static std::wstring QuoteArg(const std::wstring& value)
{
    // Escape trailing backslashes so paths like "D:\" don't escape the closing quote.
    std::wstring out = L"\"";
    size_t trailingSlashes = 0;
    for (size_t i = value.size(); i > 0 && value[i - 1] == L'\\'; --i)
    {
        trailingSlashes++;
    }

    out.append(value);
    if (trailingSlashes > 0)
    {
        out.append(trailingSlashes, L'\\');
    }

    out.push_back(L'"');
    return out;
}

static void LaunchKaloZip(const std::wstring& args)
{
    std::wstring exe = GetAppExePath();
    if (!PathFileExistsW(exe.c_str()))
        return;

    std::wstring cmdLine = L"\"" + exe + L"\" " + args;
    STARTUPINFOW si = {};
    si.cb = sizeof(si);
    PROCESS_INFORMATION pi = {};

    std::vector<wchar_t> mutableCmd(cmdLine.begin(), cmdLine.end());
    mutableCmd.push_back(L'\0');

    if (CreateProcessW(
            exe.c_str(),
            mutableCmd.data(),
            nullptr,
            nullptr,
            FALSE,
            0,
            nullptr,
            nullptr,
            &si,
            &pi))
    {
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
    }
}

// ---------------------------------------------------------------------------
// CKaloZipDropHandler (IShellExtInit + IContextMenu)
// ---------------------------------------------------------------------------
class CKaloZipDropHandler : public IShellExtInit, public IContextMenu
{
public:
    CKaloZipDropHandler() : m_refCount(1)
    {
        InterlockedIncrement(&g_dllRefCount);
    }

    ~CKaloZipDropHandler()
    {
        InterlockedDecrement(&g_dllRefCount);
    }

    // IUnknown
    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IShellExtInit))
        {
            *ppv = static_cast<IShellExtInit*>(this);
        }
        else if (IsEqualIID(riid, IID_IContextMenu))
        {
            *ppv = static_cast<IContextMenu*>(this);
        }
        else
        {
            return E_NOINTERFACE;
        }
        AddRef();
        return S_OK;
    }

    IFACEMETHODIMP_(ULONG) AddRef() override
    {
        return InterlockedIncrement(&m_refCount);
    }

    IFACEMETHODIMP_(ULONG) Release() override
    {
        ULONG c = InterlockedDecrement(&m_refCount);
        if (c == 0)
            delete this;
        return c;
    }

    // IShellExtInit
    IFACEMETHODIMP Initialize(PCIDLIST_ABSOLUTE pidlFolder, IDataObject* pDataObj, HKEY /*hkeyProgID*/) override
    {
        m_targetFolder.clear();
        m_archives.clear();

        if (!pidlFolder || !pDataObj)
            return E_INVALIDARG;

        wchar_t targetPath[MAX_PATH] = {};
        if (!SHGetPathFromIDListW(pidlFolder, targetPath))
            return E_FAIL;

        m_targetFolder = targetPath;

        FORMATETC fe = { CF_HDROP, nullptr, DVASPECT_CONTENT, -1, TYMED_HGLOBAL };
        STGMEDIUM stm = {};
        if (FAILED(pDataObj->GetData(&fe, &stm)))
            return E_FAIL;

        HDROP hDrop = static_cast<HDROP>(GlobalLock(stm.hGlobal));
        if (hDrop)
        {
            UINT count = DragQueryFileW(hDrop, 0xFFFFFFFF, nullptr, 0);
            for (UINT i = 0; i < count; i++)
            {
                UINT len = DragQueryFileW(hDrop, i, nullptr, 0);
                if (len == 0) continue;
                std::wstring filePath(len, L'\0');
                DragQueryFileW(hDrop, i, &filePath[0], len + 1);
                if (IsSupportedArchive(filePath))
                {
                    m_archives.push_back(filePath);
                }
            }
            GlobalUnlock(stm.hGlobal);
        }

        ReleaseStgMedium(&stm);
        return m_archives.empty() ? E_FAIL : S_OK;
    }

    // IContextMenu
    IFACEMETHODIMP QueryContextMenu(HMENU hMenu, UINT indexMenu, UINT idCmdFirst, UINT /*idCmdLast*/, UINT uFlags) override
    {
        if (uFlags & CMF_DEFAULTONLY)
            return MAKE_HRESULT(SEVERITY_SUCCESS, 0, 0);

        if (m_archives.empty() || m_targetFolder.empty())
            return MAKE_HRESULT(SEVERITY_SUCCESS, 0, 0);

        UINT pos = indexMenu;
        InsertMenuW(hMenu, pos++, MF_BYPOSITION | MF_SEPARATOR, 0, nullptr);

        // Command 0: Extract here
        InsertMenuW(hMenu, pos++, MF_BYPOSITION | MF_STRING, idCmdFirst + 0, L"Extract here (KaloZip)");

        // Command 1: Extract to "<stem>\"
        std::wstring subLabel = m_archives.size() == 1
            ? L"Extract to \"" + GetArchiveStem(m_archives[0]) + L"\\\" (KaloZip)"
            : L"Extract each to separate folder (KaloZip)";
        InsertMenuW(hMenu, pos++, MF_BYPOSITION | MF_STRING, idCmdFirst + 1, subLabel.c_str());

        // Command 2: Open Extract dialog
        InsertMenuW(hMenu, pos++, MF_BYPOSITION | MF_STRING, idCmdFirst + 2, L"Extract to... (KaloZip)");

        InsertMenuW(hMenu, pos++, MF_BYPOSITION | MF_SEPARATOR, 0, nullptr);
        return MAKE_HRESULT(SEVERITY_SUCCESS, 0, 3);
    }

    IFACEMETHODIMP InvokeCommand(LPCMINVOKECOMMANDINFO pici) override
    {
        if (!pici || HIWORD(pici->lpVerb) != 0)
            return E_FAIL;

        UINT cmd = LOWORD(pici->lpVerb);
        if (m_archives.empty() || m_targetFolder.empty())
            return E_FAIL;

        if (cmd == 0)
        {
            for (const auto& arch : m_archives)
            {
                LaunchKaloZip(L"--extract-to " + QuoteArg(arch) + L" " + QuoteArg(m_targetFolder));
            }
            return S_OK;
        }
        if (cmd == 1)
        {
            for (const auto& arch : m_archives)
            {
                LaunchKaloZip(L"--extract-to-sub " + QuoteArg(arch) + L" " + QuoteArg(m_targetFolder));
            }
            return S_OK;
        }
        if (cmd == 2)
        {
            LaunchKaloZip(L"--extract " + QuoteArg(m_archives[0]));
            return S_OK;
        }

        return E_FAIL;
    }

    IFACEMETHODIMP GetCommandString(UINT_PTR idCmd, UINT uType, UINT* /*pReserved*/, CHAR* pszName, UINT cchMax) override
    {
        if (!pszName || cchMax == 0) return E_INVALIDARG;

        const wchar_t* help = L"Extract archive with KaloZip";
        if (idCmd == 0) help = L"Extract archive contents directly into this folder using KaloZip";
        else if (idCmd == 1) help = L"Extract archive into a new subfolder here using KaloZip";
        else if (idCmd == 2) help = L"Open the KaloZip Extract dialog for this archive";

        if (uType == GCS_HELPTEXTW)
        {
            StringCchCopyW(reinterpret_cast<wchar_t*>(pszName), cchMax, help);
            return S_OK;
        }
        return E_NOTIMPL;
    }

private:
    LONG m_refCount;
    std::wstring m_targetFolder;
    std::vector<std::wstring> m_archives;
};

// ---------------------------------------------------------------------------
// IClassFactory
// ---------------------------------------------------------------------------
class CKaloZipClassFactory : public IClassFactory
{
public:
    CKaloZipClassFactory() : m_refCount(1)
    {
        InterlockedIncrement(&g_dllRefCount);
    }

    ~CKaloZipClassFactory()
    {
        InterlockedDecrement(&g_dllRefCount);
    }

    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IClassFactory))
        {
            *ppv = static_cast<IClassFactory*>(this);
            AddRef();
            return S_OK;
        }
        return E_NOINTERFACE;
    }

    IFACEMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&m_refCount); }

    IFACEMETHODIMP_(ULONG) Release() override
    {
        ULONG c = InterlockedDecrement(&m_refCount);
        if (c == 0) delete this;
        return c;
    }

    IFACEMETHODIMP CreateInstance(IUnknown* pUnkOuter, REFIID riid, void** ppv) override
    {
        if (pUnkOuter) return CLASS_E_NOAGGREGATION;
        CKaloZipDropHandler* handler = new (std::nothrow) CKaloZipDropHandler();
        if (!handler) return E_OUTOFMEMORY;
        HRESULT hr = handler->QueryInterface(riid, ppv);
        handler->Release();
        return hr;
    }

    IFACEMETHODIMP LockServer(BOOL fLock) override
    {
        if (fLock) InterlockedIncrement(&g_dllRefCount);
        else InterlockedDecrement(&g_dllRefCount);
        return S_OK;
    }

private:
    LONG m_refCount;
};

// ---------------------------------------------------------------------------
// DLL entry points
// ---------------------------------------------------------------------------
BOOL APIENTRY DllMain(HMODULE hModule, DWORD ul_reason_for_call, LPVOID /*lpReserved*/)
{
    if (ul_reason_for_call == DLL_PROCESS_ATTACH)
    {
        g_hModule = hModule;
        DisableThreadLibraryCalls(hModule);
    }
    return TRUE;
}

STDAPI DllCanUnloadNow()
{
    return (g_dllRefCount == 0) ? S_OK : S_FALSE;
}

STDAPI DllGetClassObject(REFCLSID rclsid, REFIID riid, LPVOID* ppv)
{
    if (!IsEqualCLSID(rclsid, CLSID_KaloZipDropHandler))
        return CLASS_E_CLASSNOTAVAILABLE;

    CKaloZipClassFactory* factory = new (std::nothrow) CKaloZipClassFactory();
    if (!factory) return E_OUTOFMEMORY;
    HRESULT hr = factory->QueryInterface(riid, ppv);
    factory->Release();
    return hr;
}
