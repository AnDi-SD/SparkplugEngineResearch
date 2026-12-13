#pragma once

#include <windows.h>
#include <d3d9.h>

#include <array>
#include <cstddef>
#include <cstdint>
#include <cwchar>

namespace native_mip_write_lock {

inline constexpr std::uintptr_t lockReturnRva = 0xabcddu;
inline constexpr std::array<unsigned char, 13> lockSite{
    0x6a, 0x10, 0x6a, 0x00, 0x8d, 0x54, 0x24, 0x30, 0x52, 0x50, 0xff, 0x51, 0x34,
};

static_assert(D3DLOCK_READONLY == 0x10);

constexpr bool IsNativeTexture(DWORD usage, D3DFORMAT format, D3DPOOL pool) noexcept {
    return usage == 0 && pool == D3DPOOL_MANAGED &&
        (format == D3DFMT_A8R8G8B8 || format == D3DFMT_DXT1 ||
         format == D3DFMT_DXT3 || format == D3DFMT_DXT5);
}

constexpr bool IsNativeMip(const D3DSURFACE_DESC& desc) noexcept {
    return desc.Type == D3DRTYPE_SURFACE && desc.Width != 0 && desc.Height != 0 &&
        desc.MultiSampleType == D3DMULTISAMPLE_NONE && IsNativeTexture(desc.Usage, desc.Format, desc.Pool);
}

constexpr bool IsNativeWriteCall(std::uintptr_t expectedReturn, std::uintptr_t caller,
                                 const D3DLOCKED_RECT* locked, const RECT* region, DWORD flags) noexcept {
    return expectedReturn != 0 && caller == expectedReturn && locked != nullptr &&
        region == nullptr && flags == D3DLOCK_READONLY;
}

class Site {
public:
    // The owned launch manifest verifies the complete game EXE before execution.
    // Check the mapped game image independently before enabling this compatibility rule.
    bool Bind(HMODULE mainModule, HMODULE adapterModule) noexcept {
        image_ = 0;
        if (mainModule == nullptr || adapterModule == nullptr || !IsSideBySideGame(mainModule, adapterModule)) {
            return false;
        }

        const auto image = reinterpret_cast<std::uintptr_t>(mainModule);
        IMAGE_DOS_HEADER dos{};
        IMAGE_NT_HEADERS32 nt{};
        constexpr std::size_t maxPeHeaderOffset = 4096 - sizeof(nt);

        if (!Read(image, dos) || dos.e_magic != IMAGE_DOS_SIGNATURE ||
            dos.e_lfanew < static_cast<LONG>(sizeof(dos)) ||
            static_cast<std::size_t>(dos.e_lfanew) > maxPeHeaderOffset ||
            !Read(image + static_cast<std::uintptr_t>(dos.e_lfanew), nt)) {
            return false;
        }

        // Shared by the verified regular and DebugMenu PC Winx images.
        if (nt.Signature != IMAGE_NT_SIGNATURE ||
            nt.FileHeader.Machine != IMAGE_FILE_MACHINE_I386 ||
            nt.FileHeader.TimeDateStamp != 0x43d5227bu || nt.FileHeader.NumberOfSections != 8 ||
            nt.FileHeader.SizeOfOptionalHeader != sizeof(IMAGE_OPTIONAL_HEADER32) ||
            nt.OptionalHeader.Magic != IMAGE_NT_OPTIONAL_HDR32_MAGIC ||
            nt.OptionalHeader.ImageBase != 0x400000u || nt.OptionalHeader.SizeOfImage != 0x160b000u ||
            nt.OptionalHeader.AddressOfEntryPoint != 0x20d8ecu || !HasExpectedInstructions(image)) {
            return false;
        }

        image_ = image;
        return true;
    }

    bool Enabled() const noexcept { return image_ != 0; }

    bool Matches(std::uintptr_t caller, const D3DLOCKED_RECT* locked, const RECT* region, DWORD flags) const noexcept {
        return Enabled() && IsNativeWriteCall(image_ + lockReturnRva, caller, locked, region, flags) &&
            HasExpectedInstructions(image_);
    }

private:
    static bool IsSideBySideGame(HMODULE mainModule, HMODULE adapterModule) noexcept {
        wchar_t gamePath[MAX_PATH]{};
        wchar_t adapterPath[MAX_PATH]{};
        const auto gameLength = GetModuleFileNameW(mainModule, gamePath, MAX_PATH);
        const auto adapterLength = GetModuleFileNameW(adapterModule, adapterPath, MAX_PATH);
        if (gameLength == 0 || gameLength >= MAX_PATH || adapterLength == 0 || adapterLength >= MAX_PATH) {
            return false;
        }

        const auto* gameFile = std::wcsrchr(gamePath, L'\\');
        const auto* adapterFile = std::wcsrchr(adapterPath, L'\\');
        if (gameFile == nullptr || adapterFile == nullptr ||
            gameFile - gamePath != adapterFile - adapterPath) {
            return false;
        }

        return (_wcsicmp(gameFile + 1, L"WinxClub.exe") == 0 ||
                _wcsicmp(gameFile + 1, L"WinxClubDebug.exe") == 0) &&
            _wcsnicmp(gamePath, adapterPath, static_cast<std::size_t>(gameFile - gamePath)) == 0;
    }

    template<class T>
    static bool Read(std::uintptr_t address, T& value) noexcept {
        SIZE_T bytes = 0;
        return ReadProcessMemory(GetCurrentProcess(), reinterpret_cast<const void*>(address),
                                 &value, sizeof(value), &bytes) != FALSE && bytes == sizeof(value);
    }

    static bool HasExpectedInstructions(std::uintptr_t image) noexcept {
        const auto siteAddress = image + lockReturnRva - lockSite.size();
        const auto address = reinterpret_cast<const void*>(siteAddress);
        MEMORY_BASIC_INFORMATION region{};
        if (VirtualQuery(address, &region, sizeof(region)) != sizeof(region) ||
            region.AllocationBase != reinterpret_cast<void*>(image) ||
            region.State != MEM_COMMIT || region.Type != MEM_IMAGE || region.Protect != PAGE_EXECUTE_READ) {
            return false;
        }

        // Never read across a mapped-region boundary.
        const auto regionOffset = siteAddress - reinterpret_cast<std::uintptr_t>(region.BaseAddress);
        std::array<unsigned char, lockSite.size()> instructions{};
        return regionOffset <= region.RegionSize && instructions.size() <= region.RegionSize - regionOffset &&
            Read(siteAddress, instructions) && instructions == lockSite;
    }

    std::uintptr_t image_ = 0;
};

} // namespace native_mip_write_lock
