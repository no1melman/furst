enable_language(C)

string(TOLOWER "${CMAKE_SYSTEM_NAME}" FURST_RT_OS)
if(NOT IS_DIRECTORY "${CMAKE_CURRENT_SOURCE_DIR}/src/${FURST_RT_OS}")
    message(FATAL_ERROR "the Furst runtime has no implementation for ${CMAKE_SYSTEM_NAME}")
endif()

add_library(furst_rt_core OBJECT
    src/alloc.c
    src/args.c
    src/panic.c
    src/${FURST_RT_OS}/io.c
)
target_include_directories(furst_rt_core PUBLIC include)

add_library(furst_rt STATIC
    $<TARGET_OBJECTS:furst_rt_core>
    src/start.c
)
target_include_directories(furst_rt PUBLIC include)

set_target_properties(furst_rt_core furst_rt PROPERTIES
    C_STANDARD 17
    C_STANDARD_REQUIRED ON
    C_EXTENSIONS OFF
    POSITION_INDEPENDENT_CODE ON
    ARCHIVE_OUTPUT_DIRECTORY ${CMAKE_BINARY_DIR}
)

if(DEFINED ROOT_BUILD_DIR)
    add_custom_command(TARGET furst_rt POST_BUILD
        COMMAND ${CMAKE_COMMAND} -E make_directory ${ROOT_BUILD_DIR}
        COMMAND ${CMAKE_COMMAND} -E copy $<TARGET_FILE:furst_rt> ${ROOT_BUILD_DIR}/
        COMMENT "Copying libfurst_rt.a to ${ROOT_BUILD_DIR}"
    )
endif()
