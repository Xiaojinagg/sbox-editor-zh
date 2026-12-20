# Changelog

## 0.2.0 - 2026-12-20

- Added the **编辑器汉化 → 切换回英文** menu action. It switches the current editor session back to English immediately, including already-created widgets, menus, and native Qt menu text, without uninstalling the package.
- Reopening the editor restores Chinese, since the switch is session-only.
- Release package renamed to `sbox-editor-zh-0.2.0.zip`; installation remains drag-into-s&box-root only.
- Verified the switched UI restores all 103 captured original-English UI fields, leaving only the plugin's own “编辑器汉化” menu label in Chinese.

## 0.1.0 - 2026-12-20

- First public release.
- Global installation: `addons/tools/Code/Editor/EditorZhGlobal` is compiled with the shared editor library and loads for every project.
- Release package `sbox-editor-zh-0.1.0.zip` uses a drag-into-s&box-root layout containing `addons` and `editor-plugins` folders.
- Added runtime Harmony patches for editor widgets, menus, native menu text, and Inspector metadata.
- Added 356-entry Simplified Chinese dictionary, HTML tooltip text-node translation, and missing-text reporting.
- Added MIT license for this project's source and dictionary, with Harmony's MIT license included.
- Verified against s&box 26.12.18 / .NET 11.
