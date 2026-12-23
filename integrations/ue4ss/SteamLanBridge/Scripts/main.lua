-- SteamLanBridge native loader for UE4SS Lua mods.
-- Put this folder under <game>/Binaries/Win64/ue4ss/Mods/ (or the Mods folder
-- used by your UE4SS install), next to SteamLanBridge.dll and slb_config.ini.

local source = debug.getinfo(1, "S").source
local scriptPath = source:sub(1, 1) == "@" and source:sub(2) or source
local scriptDir = scriptPath:match("^(.*[\\/])") or ".\\"
local parentDir = scriptDir:match("^(.*)[\\/]Scripts[\\/]$")
local modDir = parentDir and (parentDir .. "\\") or scriptDir
local dllPath = modDir .. "SteamLanBridge.dll"

local loader, loadError = package.loadlib(dllPath, "luaopen_slb")
if not loader then
    print("[SteamLanBridge] native load failed: " .. tostring(loadError))
    return
end

loader()
print("[SteamLanBridge] native core loaded: " .. dllPath)
