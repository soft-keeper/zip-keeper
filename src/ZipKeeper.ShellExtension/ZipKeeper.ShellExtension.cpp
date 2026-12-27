// ZipKeeper Windows 11 modern context menu extension.
// Implements IExplorerCommand and exposes two packaged COM classes:
//   - selection class (* and Directory): archive extraction menu or compression menu
//   - background class (Directory\Background): new archive menu
// The DLL is loaded by the shell COM surrogate from the sparse MSIX external location.

#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#define WIN32_LEAN_AND_MEAN

#include <windows.h>
#include <shobjidl_core.h>
#include <shlwapi.h>

#include <algorithm>
#include <atomic>
#include <string>
#include <vector>

// ------------------------------------------------------------------ GUIDs

static const CLSID CLSID_ZipKeeperSelection =
    {0xFCD95DF4, 0xEE9D, 0x4B4F, {0xB3, 0xEF, 0xEA, 0x27, 0x24, 0x35, 0x1A, 0xF8}};
static const CLSID CLSID_ZipKeeperBackground =
    {0x30F8DC84, 0xCA62, 0x4099, {0x85, 0x26, 0x47, 0xDC, 0xF9, 0x27, 0x59, 0x59}};

static const GUID GUID_RootSelection =
    {0x0493BF0E, 0x9048, 0x488A, {0x96, 0xBB, 0xEA, 0x15, 0x54, 0xDF, 0x4F, 0x2A}};
static const GUID GUID_RootBackground =
    {0x45F019C4, 0x839C, 0x4F48, {0xB5, 0x53, 0xFD, 0x42, 0xF9, 0x21, 0x70, 0x47}};
static const GUID GUID_ExtractHere =
    {0xB31946E1, 0xC788, 0x422A, {0x9E, 0x98, 0x4F, 0x65, 0xB9, 0xBC, 0x1B, 0xFE}};
static const GUID GUID_ExtractFolder =
    {0xE7916544, 0x6FE8, 0x4838, {0xA3, 0x7A, 0x20, 0x7F, 0x02, 0x18, 0x9E, 0xE0}};
static const GUID GUID_ExtractTo =
    {0xC0EF86D0, 0x8944, 0x4056, {0xB9, 0xE8, 0xA7, 0xCB, 0x6B, 0x56, 0xA4, 0x3E}};
static const GUID GUID_Open =
    {0xB7C643CF, 0xF4DA, 0x4688, {0xB2, 0x3B, 0xAA, 0x28, 0xC0, 0xB0, 0xD0, 0x78}};
static const GUID GUID_TestArchive =
    {0x7EEFE829, 0xEBDD, 0x48D1, {0x9B, 0xB2, 0x7E, 0x2B, 0xDB, 0x14, 0x26, 0x58}};
static const GUID GUID_ArchiveInfo =
    {0xE11EB93F, 0xE754, 0x421C, {0x8D, 0x69, 0x15, 0x0A, 0xF0, 0x8E, 0x16, 0x30}};
static const GUID GUID_Compress =
    {0x0493BF0E, 0x9048, 0x488A, {0x96, 0xBB, 0xEA, 0x15, 0x54, 0xDF, 0x4F, 0x2B}};
static const GUID GUID_NewArchive =
    {0x45F019C4, 0x839C, 0x4F48, {0xB5, 0x53, 0xFD, 0x42, 0xF9, 0x21, 0x70, 0x48}};

// ------------------------------------------------------------------ helpers

static HMODULE g_module = nullptr;

// Returns the path stored in "ZipKeeper.home" next to the DLL. The sparse package
// external location is staged in %LOCALAPPDATA%\ZipKeeper\ShellExtension, so the
// real application path (which may live in Program Files) is recorded in that file.
static std::wstring ReadConfiguredExecutablePath()
{
    static const std::wstring cached = []
    {
        std::vector<wchar_t> buffer(32768);
        DWORD length = GetModuleFileNameW(g_module, buffer.data(), static_cast<DWORD>(buffer.size()));
        if (length == 0) return std::wstring();
        std::wstring modulePath(buffer.data(), length);
        auto slash = modulePath.find_last_of(L"\\/");
        if (slash == std::wstring::npos) return std::wstring();
        std::wstring targetFile = modulePath.substr(0, slash + 1) + L"ZipKeeper.home";

        HANDLE file = CreateFileW(targetFile.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                                  nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (file == INVALID_HANDLE_VALUE) return std::wstring();
        char data[4096];
        DWORD read = 0;
        BOOL ok = ReadFile(file, data, sizeof(data), &read, nullptr);
        CloseHandle(file);
        if (!ok || read == 0) return std::wstring();

        size_t start = 0;
        if (read >= 3 && static_cast<unsigned char>(data[0]) == 0xEF &&
            static_cast<unsigned char>(data[1]) == 0xBB && static_cast<unsigned char>(data[2]) == 0xBF)
        {
            start = 3;
        }
        auto isSpace = [](char c) { return c == '\r' || c == '\n' || c == ' ' || c == '\t'; };
        while (start < read && isSpace(data[start])) ++start;
        size_t end = read;
        while (end > start && isSpace(data[end - 1])) --end;
        if (end <= start) return std::wstring();

        int wideLength = MultiByteToWideChar(CP_UTF8, 0, data + start, static_cast<int>(end - start), nullptr, 0);
        if (wideLength <= 0) return std::wstring();
        std::wstring result(static_cast<size_t>(wideLength), L'\0');
        MultiByteToWideChar(CP_UTF8, 0, data + start, static_cast<int>(end - start), result.data(), wideLength);
        if (GetFileAttributesW(result.c_str()) == INVALID_FILE_ATTRIBUTES) return std::wstring();
        return result;
    }();
    return cached;
}

static std::wstring GetExecutablePath()
{
    static const std::wstring cached = []
    {
        std::wstring configured = ReadConfiguredExecutablePath();
        if (!configured.empty()) return configured;

        std::vector<wchar_t> buffer(32768);
        DWORD length = GetModuleFileNameW(g_module, buffer.data(), static_cast<DWORD>(buffer.size()));
        std::wstring modulePath(buffer.data(), length);
        auto slash = modulePath.find_last_of(L"\\/");
        if (slash == std::wstring::npos) return std::wstring(L"ZipKeeper.exe");
        return modulePath.substr(0, slash + 1) + L"ZipKeeper.exe";
    }();
    return cached;
}

static std::wstring QuoteArg(const std::wstring& arg)
{
    std::wstring result = L"\"";
    size_t backslashes = 0;
    for (wchar_t c : arg)
    {
        if (c == L'\\')
        {
            ++backslashes;
            result += c;
        }
        else if (c == L'"')
        {
            result.append(backslashes + 1, L'\\');
            result += c;
            backslashes = 0;
        }
        else
        {
            backslashes = 0;
            result += c;
        }
    }
    result.append(backslashes, L'\\');
    result += L'"';
    return result;
}

static bool EndsWithIgnoreCase(const std::wstring& text, const wchar_t* suffix)
{
    const size_t suffixLength = wcslen(suffix);
    return text.size() >= suffixLength &&
           _wcsicmp(text.c_str() + text.size() - suffixLength, suffix) == 0;
}

static bool IsArchivePath(const std::wstring& path)
{
    static const wchar_t* extensions[] = {
        L".zip", L".7z", L".rar", L".tar", L".gz", L".tgz",
        L".bz2", L".xz", L".iso", L".cab", L".wim", L".arj", L".lzh"
    };
    for (const wchar_t* extension : extensions)
    {
        if (EndsWithIgnoreCase(path, extension)) return true;
    }
    return false;
}

static std::wstring FileNameOf(const std::wstring& path)
{
    auto slash = path.find_last_of(L"\\/");
    return slash == std::wstring::npos ? path : path.substr(slash + 1);
}

static std::wstring GetArchiveBaseName(const std::wstring& path)
{
    auto name = FileNameOf(path);
    static const wchar_t* doubleExtensions[] = {L".tar.gz", L".tar.bz2", L".tar.xz"};
    for (const wchar_t* suffix : doubleExtensions)
    {
        if (EndsWithIgnoreCase(name, suffix) && name.size() > wcslen(suffix))
            return name.substr(0, name.size() - wcslen(suffix));
    }
    auto dot = name.find_last_of(L'.');
    if (dot != std::wstring::npos && dot > 0) return name.substr(0, dot);
    return name;
}

static bool IsDirectoryPath(const std::wstring& path)
{
    DWORD attributes = GetFileAttributesW(path.c_str());
    return attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_DIRECTORY) != 0;
}

static std::vector<std::wstring> ReadSelectionPaths(IShellItemArray* items)
{
    std::vector<std::wstring> paths;
    if (!items) return paths;
    DWORD count = 0;
    if (FAILED(items->GetCount(&count)) || count == 0 || count > 2000) return paths;
    paths.reserve(count);
    for (DWORD i = 0; i < count; ++i)
    {
        IShellItem* item = nullptr;
        if (FAILED(items->GetItemAt(i, &item)) || !item) return {};
        PWSTR raw = nullptr;
        HRESULT hr = item->GetDisplayName(SIGDN_FILESYSPATH, &raw);
        item->Release();
        if (FAILED(hr) || !raw) return {};
        paths.emplace_back(raw);
        CoTaskMemFree(raw);
    }
    return paths;
}

static HRESULT LaunchZipKeeper(const std::wstring& arguments)
{
    std::wstring exe = GetExecutablePath();
    if (GetFileAttributesW(exe.c_str()) == INVALID_FILE_ATTRIBUTES)
        return HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND);

    std::wstring commandLine = QuoteArg(exe);
    if (!arguments.empty())
    {
        commandLine += L' ';
        commandLine += arguments;
    }
    std::vector<wchar_t> mutableCommand(commandLine.begin(), commandLine.end());
    mutableCommand.push_back(L'\0');

    auto slash = exe.find_last_of(L"\\/");
    std::wstring workingDirectory = slash == std::wstring::npos ? L"" : exe.substr(0, slash);

    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    PROCESS_INFORMATION process{};
    if (!CreateProcessW(exe.c_str(), mutableCommand.data(), nullptr, nullptr, FALSE,
                        CREATE_UNICODE_ENVIRONMENT, nullptr, workingDirectory.c_str(),
                        &startup, &process))
    {
        return HRESULT_FROM_WIN32(GetLastError());
    }
    CloseHandle(process.hThread);
    CloseHandle(process.hProcess);
    return S_OK;
}

// ------------------------------------------------------------------ command

enum class RootMode { Selection, Background };

enum class LeafAction
{
    ExtractHere,
    ExtractFolder,
    ExtractTo,
    Open,
    TestArchive,
    ArchiveInfo,
    Compress,
    NewArchive,
};

struct MenuEntry
{
    LeafAction action;
    std::wstring title;
};

class ZipKeeperCommand final : public IExplorerCommand
{
public:
    static ZipKeeperCommand* CreateRoot(RootMode mode)
    {
        auto* command = new ZipKeeperCommand();
        command->_isRoot = true;
        command->_rootMode = mode;
        return command;
    }

    static ZipKeeperCommand* CreateLeaf(LeafAction action, const std::vector<std::wstring>& paths, const std::wstring& title)
    {
        auto* command = new ZipKeeperCommand();
        command->_isRoot = false;
        command->_action = action;
        command->_paths = paths;
        command->_title = title;
        return command;
    }

    // IUnknown
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        if (riid == __uuidof(IUnknown) || riid == __uuidof(IExplorerCommand))
        {
            *ppv = static_cast<IExplorerCommand*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }

    ULONG STDMETHODCALLTYPE AddRef() override
    {
        return ++_refCount;
    }

    ULONG STDMETHODCALLTYPE Release() override
    {
        ULONG remaining = --_refCount;
        if (remaining == 0) delete this;
        return remaining;
    }

    // IExplorerCommand
    HRESULT STDMETHODCALLTYPE GetTitle(IShellItemArray* items, LPWSTR* name) override
    {
        if (!name) return E_POINTER;
        if (_isRoot)
        {
            UpdateSelection(items);
            return SHStrDupW(L"ZipKeeper", name);
        }
        return SHStrDupW(_title.c_str(), name);
    }

    HRESULT STDMETHODCALLTYPE GetIcon(IShellItemArray* items, LPWSTR* icon) override
    {
        if (_isRoot) UpdateSelection(items);
        if (!icon) return E_POINTER;
        std::wstring location = GetExecutablePath() + L",0";
        return SHStrDupW(location.c_str(), icon);
    }

    HRESULT STDMETHODCALLTYPE GetToolTip(IShellItemArray* items, LPWSTR* toolTip) override
    {
        if (_isRoot) UpdateSelection(items);
        if (!toolTip) return E_POINTER;
        *toolTip = nullptr;
        if (_isRoot) return SHStrDupW(L"ZipKeeper 压缩文件管理器", toolTip);
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetCanonicalName(GUID* commandName) override
    {
        if (!commandName) return E_POINTER;
        if (_isRoot)
        {
            *commandName = _rootMode == RootMode::Selection ? GUID_RootSelection : GUID_RootBackground;
            return S_OK;
        }
        switch (_action)
        {
            case LeafAction::ExtractHere: *commandName = GUID_ExtractHere; break;
            case LeafAction::ExtractFolder: *commandName = GUID_ExtractFolder; break;
            case LeafAction::ExtractTo: *commandName = GUID_ExtractTo; break;
            case LeafAction::Open: *commandName = GUID_Open; break;
            case LeafAction::TestArchive: *commandName = GUID_TestArchive; break;
            case LeafAction::ArchiveInfo: *commandName = GUID_ArchiveInfo; break;
            case LeafAction::Compress: *commandName = GUID_Compress; break;
            case LeafAction::NewArchive: *commandName = GUID_NewArchive; break;
            default: *commandName = GUID_NULL; break;
        }
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetState(IShellItemArray* items, BOOL /*okToBeSlow*/, EXPCMDSTATE* state) override
    {
        if (!state) return E_POINTER;
        if (_isRoot)
        {
            UpdateSelection(items);
            *state = (_paths.empty() && _rootMode != RootMode::Background) ? ECS_HIDDEN : ECS_ENABLED;
            return S_OK;
        }
        *state = ECS_ENABLED;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE Invoke(IShellItemArray* items, IBindCtx* /*bindContext*/) override
    {
        if (_isRoot) return S_OK;
        std::vector<std::wstring> paths = _paths;
        if (paths.empty()) paths = ReadSelectionPaths(items);
        if (paths.empty())
        {
            // Directory\Background gets a null IShellItemArray in GetState/GetTitle,
            // and the folder path only in Invoke's psiItemArray. Keep graceful fallbacks.
            if (_action == LeafAction::Open) return LaunchZipKeeper(L"");
            if (_action == LeafAction::NewArchive) return LaunchZipKeeper(L"--new-archive");
            return E_FAIL;
        }

        std::wstring arguments;
        switch (_action)
        {
            case LeafAction::ExtractHere:
                arguments = L"--extract-here " + QuoteArg(paths[0]);
                break;
            case LeafAction::ExtractFolder:
                arguments = L"--extract-folder " + QuoteArg(paths[0]);
                break;
            case LeafAction::ExtractTo:
                arguments = L"--extract-to " + QuoteArg(paths[0]);
                break;
            case LeafAction::TestArchive:
                arguments = L"--test-archive " + QuoteArg(paths[0]);
                break;
            case LeafAction::ArchiveInfo:
                arguments = L"--archive-info " + QuoteArg(paths[0]);
                break;
            case LeafAction::NewArchive:
                arguments = L"--new-archive " + QuoteArg(paths[0]);
                break;
            case LeafAction::Open:
                arguments = QuoteArg(paths[0]);
                break;
            case LeafAction::Compress:
                arguments = L"--compress";
                for (const auto& path : paths)
                {
                    arguments += L' ';
                    arguments += QuoteArg(path);
                }
                break;
        }
        return LaunchZipKeeper(arguments);
    }

    HRESULT STDMETHODCALLTYPE GetFlags(EXPCMDFLAGS* flags) override
    {
        if (!flags) return E_POINTER;
        *flags = _isRoot ? ECF_HASSUBCOMMANDS : ECF_DEFAULT;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE EnumSubCommands(IEnumExplorerCommand** enumerator) override;
    // Implemented after ZipKeeperEnumCommand is declared.

private:
    ZipKeeperCommand() = default;

    void UpdateSelection(IShellItemArray* items)
    {
        if (items) _paths = ReadSelectionPaths(items);
    }

    std::vector<MenuEntry> BuildEntries() const
    {
        if (_rootMode == RootMode::Background && _isRoot)
        {
            return {
                {LeafAction::NewArchive, L"在此处新建 ZipKeeper 压缩包..."},
                {LeafAction::Open, L"打开 ZipKeeper"},
            };
        }
        if (_paths.size() == 1 && IsArchivePath(_paths[0]))
        {
            auto baseName = GetArchiveBaseName(_paths[0]);
            if (baseName.empty()) baseName = L"同名文件夹";
            return {
                {LeafAction::ExtractHere, L"解压到此处"},
                {LeafAction::ExtractFolder, L"解压到 " + baseName + L"\\"},
                {LeafAction::ExtractTo, L"解压到其他文件夹..."},
                {LeafAction::Open, L"用 ZipKeeper 打开..."},
                {LeafAction::TestArchive, L"测试压缩包..."},
                {LeafAction::ArchiveInfo, L"压缩包信息..."},
            };
        }
        if (_paths.size() == 1 && IsDirectoryPath(_paths[0]))
        {
            return {
                {LeafAction::Compress, L"压缩到 ZipKeeper 压缩包..."},
                {LeafAction::Open, L"用 ZipKeeper 打开"},
            };
        }
        return {
            {LeafAction::Compress, L"压缩到 ZipKeeper 压缩包..."},
        };
    }

    friend class ZipKeeperEnumCommand;

    std::atomic<ULONG> _refCount{1};
    bool _isRoot = false;
    RootMode _rootMode = RootMode::Selection;
    LeafAction _action = LeafAction::Compress;
    std::vector<std::wstring> _paths;
    std::wstring _title;
};

class ZipKeeperEnumCommand final : public IEnumExplorerCommand
{
public:
    ZipKeeperEnumCommand(const std::vector<MenuEntry>& entries, const std::vector<std::wstring>& paths)
    {
        _commands.reserve(entries.size());
        for (const auto& entry : entries)
        {
            _commands.push_back(ZipKeeperCommand::CreateLeaf(entry.action, paths, entry.title));
        }
    }

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        if (riid == __uuidof(IUnknown) || riid == __uuidof(IEnumExplorerCommand))
        {
            *ppv = static_cast<IEnumExplorerCommand*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }

    ULONG STDMETHODCALLTYPE AddRef() override
    {
        return ++_refCount;
    }

    ULONG STDMETHODCALLTYPE Release() override
    {
        ULONG remaining = --_refCount;
        if (remaining == 0) delete this;
        return remaining;
    }

    HRESULT STDMETHODCALLTYPE Next(ULONG count, IExplorerCommand** commands, ULONG* fetched) override
    {
        if (!commands) return E_POINTER;
        ULONG produced = 0;
        while (produced < count && _index < _commands.size())
        {
            IExplorerCommand* command = _commands[_index++];
            command->AddRef();
            commands[produced++] = command;
        }
        if (fetched) *fetched = produced;
        return produced == count ? S_OK : S_FALSE;
    }

    HRESULT STDMETHODCALLTYPE Skip(ULONG count) override
    {
        size_t next = _index + count;
        if (next > _commands.size()) next = _commands.size();
        _index = next;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE Reset() override
    {
        _index = 0;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE Clone(IEnumExplorerCommand** enumerator) override
    {
        if (!enumerator) return E_POINTER;
        auto* clone = new ZipKeeperEnumCommand();
        clone->_index = _index;
        clone->_commands = _commands;
        for (auto* command : clone->_commands) command->AddRef();
        *enumerator = clone;
        return S_OK;
    }

private:
    ZipKeeperEnumCommand() = default;

    ~ZipKeeperEnumCommand()
    {
        for (auto* command : _commands) command->Release();
    }

    std::atomic<ULONG> _refCount{1};
    std::vector<ZipKeeperCommand*> _commands;
    size_t _index = 0;
};

HRESULT STDMETHODCALLTYPE ZipKeeperCommand::EnumSubCommands(IEnumExplorerCommand** enumerator)
{
    if (!enumerator) return E_POINTER;
    *enumerator = nullptr;
    if (!_isRoot) return E_NOTIMPL;
    auto entries = BuildEntries();
    if (entries.empty()) return E_NOTIMPL;
    *enumerator = new ZipKeeperEnumCommand(entries, _paths);
    return S_OK;
}

// ------------------------------------------------------------------ class factory

class ZipKeeperClassFactory final : public IClassFactory
{
public:
    explicit ZipKeeperClassFactory(RootMode mode) : _mode(mode) {}

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        if (riid == __uuidof(IUnknown) || riid == __uuidof(IClassFactory))
        {
            *ppv = static_cast<IClassFactory*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }

    ULONG STDMETHODCALLTYPE AddRef() override
    {
        return ++_refCount;
    }

    ULONG STDMETHODCALLTYPE Release() override
    {
        ULONG remaining = --_refCount;
        if (remaining == 0) delete this;
        return remaining;
    }

    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer, REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        *ppv = nullptr;
        if (outer) return CLASS_E_NOAGGREGATION;
        ZipKeeperCommand* command = ZipKeeperCommand::CreateRoot(_mode);
        HRESULT hr = command->QueryInterface(riid, ppv);
        command->Release();
        return hr;
    }

    HRESULT STDMETHODCALLTYPE LockServer(BOOL) override
    {
        return S_OK;
    }

private:
    std::atomic<ULONG> _refCount{1};
    RootMode _mode;
};

// ------------------------------------------------------------------ DLL exports

extern "C" BOOL WINAPI DllMain(HMODULE module, DWORD reason, LPVOID /*reserved*/)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_module = module;
        DisableThreadLibraryCalls(module);
    }
    return TRUE;
}

STDAPI DllCanUnloadNow()
{
    // Keep the module loaded for the lifetime of the surrogate host process.
    return S_FALSE;
}

STDAPI DllGetClassObject(REFCLSID clsid, REFIID riid, LPVOID* ppv)
{
    if (!ppv) return E_POINTER;
    *ppv = nullptr;
    RootMode mode;
    if (IsEqualCLSID(clsid, CLSID_ZipKeeperSelection))
        mode = RootMode::Selection;
    else if (IsEqualCLSID(clsid, CLSID_ZipKeeperBackground))
        mode = RootMode::Background;
    else
        return CLASS_E_CLASSNOTAVAILABLE;

    auto* factory = new ZipKeeperClassFactory(mode);
    HRESULT hr = factory->QueryInterface(riid, ppv);
    factory->Release();
    return hr;
}

STDAPI DllRegisterServer()
{
    return S_OK;
}

STDAPI DllUnregisterServer()
{
    return S_OK;
}
