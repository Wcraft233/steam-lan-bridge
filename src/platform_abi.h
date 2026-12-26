#pragma once

// Steamworks exports C functions and C++ interfaces. Win32 member functions
// receive the object in ECX; leave EDX unused in the static callback signature.
#if defined(_M_IX86) || defined(__i386__)
#define SLB_STEAM_SELF [[maybe_unused]] void* self, void*
#define SLB_EOS_NAME(name, bytes) "_" #name "@" #bytes
inline constexpr wchar_t kSteamApiLibrary[] = L"steam_api.dll";
inline constexpr wchar_t kEosLibrary[] = L"EOSSDK-Win32-Shipping.dll";
#elif defined(_M_X64) || defined(__x86_64__)
#define SLB_STEAM_SELF [[maybe_unused]] void* self
#define SLB_EOS_NAME(name, bytes) #name
inline constexpr wchar_t kSteamApiLibrary[] = L"steam_api64.dll";
inline constexpr wchar_t kEosLibrary[] = L"EOSSDK-Win64-Shipping.dll";
#else
#error SteamLanBridge supports Windows x86 and x64.
#endif
