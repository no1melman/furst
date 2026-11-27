enable_language(C)

add_library(furst_rt_core OBJECT
    src/alloc.c
    src/args.c
    src/panic.c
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
