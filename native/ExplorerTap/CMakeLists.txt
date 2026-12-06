cmake_minimum_required(VERSION 3.21)
project(PrismaExplorerTap LANGUAGES CXX)

if(NOT MSVC)
  message(FATAL_ERROR "PrismaExplorerTap se compila con MSVC (Visual Studio 2022+).")
endif()

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
# CRT estático: no depender del VC++ redistributable dentro de explorer.exe
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")

add_library(PrismaExplorerTap SHARED ExplorerTap.cpp ExplorerTap.def Protocol.h)

target_compile_definitions(PrismaExplorerTap PRIVATE UNICODE _UNICODE NOMINMAX)
target_compile_options(PrismaExplorerTap PRIVATE /W4 /permissive- /utf-8 /EHsc /bigobj)

# Headers de C++/WinRT que vienen con el Windows SDK
if(DEFINED ENV{WindowsSdkDir} AND DEFINED ENV{WindowsSDKVersion})
  string(REGEX REPLACE "[\\\\/]+$" "" _sdkver "$ENV{WindowsSDKVersion}")
  target_include_directories(PrismaExplorerTap PRIVATE "$ENV{WindowsSdkDir}/Include/${_sdkver}/cppwinrt")
endif()

target_link_libraries(PrismaExplorerTap PRIVATE windowsapp ole32 oleaut32 user32)
