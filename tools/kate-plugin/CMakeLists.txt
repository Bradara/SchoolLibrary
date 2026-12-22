cmake_minimum_required(VERSION 3.20)
project(slpreviewplugin LANGUAGES CXX)

# A Kate plugin: a side panel with the live SchoolLibrary preview of the current Markdown document.
# The rendering is done by sl-md-preview (tools/SchoolLibrary.MdPreview); the panel shows its page and
# sends it the editor's text while typing.

find_package(ECM 6.0 REQUIRED NO_MODULE)
set(CMAKE_MODULE_PATH ${ECM_MODULE_PATH})

include(KDEInstallDirs)
include(KDECMakeSettings)
include(KDECompilerSettings NO_POLICY_SCOPE)

find_package(Qt6 6.5 REQUIRED COMPONENTS Core Gui Widgets Network WebEngineWidgets)
find_package(KF6 6.0 REQUIRED COMPONENTS CoreAddons TextEditor)

kcoreaddons_add_plugin(slpreviewplugin
    SOURCES slpreviewplugin.cpp
    INSTALL_NAMESPACE "kf6/ktexteditor")

target_link_libraries(slpreviewplugin PRIVATE
    Qt6::Widgets
    Qt6::Network
    Qt6::WebEngineWidgets
    KF6::CoreAddons
    KF6::TextEditor)
