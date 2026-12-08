cmake_minimum_required(VERSION 3.16)
project(CellEngine VERSION 0.1.0 LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_POSITION_INDEPENDENT_CODE ON)

if(NOT CMAKE_BUILD_TYPE AND NOT CMAKE_CONFIGURATION_TYPES)
    set(CMAKE_BUILD_TYPE Release CACHE STRING "Tipo de compilación" FORCE)
endif()

option(CELL_BUILD_TESTS "Construir las pruebas" ON)
option(CELL_BUILD_CLI "Construir cell_cli" ON)

set(CELL_SOURCES
    src/json.cpp
    src/model.cpp
    src/solver.cpp
    src/simulator.cpp
    src/cell_api.cpp
)

# Núcleo estático (pruebas y CLI) + biblioteca compartida con API C (Unity/C# P/Invoke)
add_library(cell_core STATIC ${CELL_SOURCES})
target_include_directories(cell_core PUBLIC ${CMAKE_CURRENT_SOURCE_DIR}/include)
target_compile_definitions(cell_core PUBLIC CELL_STATIC_BUILD)

add_library(cellengine SHARED ${CELL_SOURCES})
target_include_directories(cellengine PUBLIC ${CMAKE_CURRENT_SOURCE_DIR}/include)
target_compile_definitions(cellengine PRIVATE CELL_BUILDING_DLL)
set_target_properties(cellengine PROPERTIES
    CXX_VISIBILITY_PRESET hidden
    VISIBILITY_INLINES_HIDDEN ON)
if(NOT WIN32 AND NOT APPLE)
    # La biblioteca se carga dentro del editor de Unity: se enlaza estáticamente libstdc++
    # para no depender de la versión que trae el editor.
    target_link_options(cellengine PRIVATE -static-libstdc++ -static-libgcc -Wl,--no-undefined)
elseif(MINGW)
    # Windows con MinGW-w64: la DLL no debe depender de libstdc++-6.dll ni libgcc_s_seh-1.dll,
    # que no existen en un Windows normal. Solo quedan KERNEL32 y msvcrt.
    set_target_properties(cellengine PROPERTIES PREFIX "")
    target_link_options(cellengine PRIVATE -static -static-libstdc++ -static-libgcc)
    string(APPEND CMAKE_EXE_LINKER_FLAGS " -static")   # cell_cli.exe y cell_tests.exe autónomos
endif()

foreach(t cell_core cellengine)
    if(MSVC)
        target_compile_options(${t} PRIVATE /W4 /O2)
    else()
        target_compile_options(${t} PRIVATE -Wall -Wextra -O3)
    endif()
endforeach()

if(CELL_BUILD_CLI)
    add_executable(cell_cli apps/cell_cli.cpp)
    target_link_libraries(cell_cli PRIVATE cell_core)
endif()

if(CELL_BUILD_TESTS)
    enable_testing()
    add_executable(cell_tests tests/test_engine.cpp)
    target_link_libraries(cell_tests PRIVATE cell_core)
    target_compile_definitions(cell_tests PRIVATE CELL_MODEL_PATH="${CMAKE_CURRENT_SOURCE_DIR}/../data/hepatocyte.json")
    add_test(NAME cell_tests COMMAND cell_tests)
endif()
