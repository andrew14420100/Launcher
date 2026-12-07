// GIMZZY-FIX:runtime-module - written by the GIMZZY fix system (APPLICA-FIX / GIMZZY Launcher).
//! GIMZZY: the window's title and icons chosen in the launcher, and the
//! switches that turn the GIMZZY fixes on and off at start. Everything is
//! read from the environment the launcher sets, so changing a title, an
//! icon or a switch never needs a new build.
//!
//! - `LARP_WINDOW_TITLE`: the whole caption, kept for the whole session
//!   (unset: the build's own caption).
//! - `LARP_ICON_SMALL` (title bar), `LARP_ICON_BIG` (Alt+Tab),
//!   `LARP_ICON_TASKBAR` (taskbar button, with `LARP_APP_ID` and
//!   `LARP_RELAUNCH`): `.ico` files.
//! - `LARP_PS5_PROMPTS`, `LARP_TOUCHPAD_VIEW`, `LARP_MOUSE_CAPTURE`,
//!   `LARP_F2_RELEASE`: `0`, `off` or `false` turn that fix off.
//!
//! Copyright (C) 2026 GIMZZY. GPL-3.0-or-later, like larp.
#![allow(clippy::upper_case_acronyms, non_snake_case, dead_code)]

use std::collections::HashMap;
use std::ffi::c_void;
use std::sync::{Mutex, OnceLock};

/// What this build carries, read from the executable by the launcher.
#[used]
static FIX_MANIFEST: &[u8] = b"GIMZZY-FIXES/1;{{MANIFEST}};END\0";

/// Whether the GIMZZY fix behind `name` is on: `0`, `off`, `false` or `no`
/// turn it off; unset or anything else leaves it on. Read once.
pub fn switch(name: &'static str) -> bool {
    static CACHE: OnceLock<Mutex<HashMap<&'static str, bool>>> = OnceLock::new();
    let cache = CACHE.get_or_init(|| {
        std::hint::black_box(FIX_MANIFEST);
        // the engine reads its switches at start: the window keeper starts with it, before any window
        watch();
        Mutex::new(HashMap::new())
    });
    let mut map = cache.lock().unwrap_or_else(|e| e.into_inner());
    *map.entry(name).or_insert_with(|| match std::env::var(name) {
        Ok(v) => !matches!(v.trim().to_ascii_lowercase().as_str(), "0" | "off" | "false" | "no"),
        Err(_) => true,
    })
}

fn env_text(name: &str) -> Option<String> {
    std::env::var(name).ok().map(|s| s.trim().to_owned()).filter(|s| !s.is_empty())
}

fn custom_title() -> Option<&'static str> {
    static TITLE: OnceLock<Option<String>> = OnceLock::new();
    TITLE
        .get_or_init(|| env_text("LARP_WINDOW_TITLE").map(|t| t.chars().filter(|c| !c.is_control()).take(250).collect()))
        .as_deref()
}

fn wide(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

/// The window's caption: the launcher's title when one is set, else `default`.
pub fn caption(default: String) -> String {
    watch();
    custom_title().map_or(default, str::to_owned)
}

/// The window's first caption: the launcher's title when one is set.
pub fn initial_title(default: windows::core::PCWSTR) -> windows::core::PCWSTR {
    watch();
    static FIRST: OnceLock<Option<Vec<u16>>> = OnceLock::new();
    match FIRST.get_or_init(|| custom_title().map(wide)) {
        Some(text) => windows::core::PCWSTR(text.as_ptr()),
        None => default,
    }
}

type Hwnd = isize;
const WM_SETTEXT: u32 = 0x000C;
const WM_GETICON: u32 = 0x007F;
const WM_SETICON: u32 = 0x0080;
const SMTO_ABORTIFHUNG: u32 = 0x0002;
const IMAGE_ICON: u32 = 1;
const LR_LOADFROMFILE: u32 = 0x0010;
const SM_CXICON: i32 = 11;
const SM_CXSMICON: i32 = 49;

#[link(name = "user32")]
unsafe extern "system" {
    fn FindWindowExW(parent: Hwnd, after: Hwnd, class: *const u16, title: *const u16) -> Hwnd;
    fn IsWindowVisible(hwnd: Hwnd) -> i32;
    fn GetWindow(hwnd: Hwnd, cmd: u32) -> Hwnd;
    fn GetWindowLongPtrW(hwnd: Hwnd, index: i32) -> isize;
    fn GetWindowThreadProcessId(hwnd: Hwnd, pid: *mut u32) -> u32;
    fn InternalGetWindowText(hwnd: Hwnd, text: *mut u16, max: i32) -> i32;
    fn SendMessageTimeoutW(hwnd: Hwnd, msg: u32, wparam: usize, lparam: isize, flags: u32, timeout: u32, result: *mut usize) -> isize;
    fn LoadImageW(instance: isize, name: *const u16, kind: u32, cx: i32, cy: i32, flags: u32) -> isize;
    fn GetSystemMetricsForDpi(index: i32, dpi: u32) -> i32;
    fn GetDpiForWindow(hwnd: Hwnd) -> u32;
}
#[link(name = "shell32")]
unsafe extern "system" {
    fn SHGetPropertyStoreForWindow(hwnd: Hwnd, iid: *const Guid, out: *mut *mut c_void) -> i32;
}
#[link(name = "ole32")]
unsafe extern "system" {
    fn CoInitializeEx(reserved: *const c_void, flags: u32) -> i32;
}

#[repr(C)]
struct Guid(u32, u16, u16, [u8; 8]);
#[repr(C)]
struct PropKey {
    fmtid: Guid,
    pid: u32,
}
#[repr(C)]
struct PropVariant {
    vt: u16,
    reserved: [u16; 3],
    text: *const u16,
    pad: usize,
}
#[repr(C)]
struct PropertyStoreVtbl {
    query_interface: usize,
    add_ref: usize,
    release: unsafe extern "system" fn(*mut c_void) -> u32,
    get_count: usize,
    get_at: usize,
    get_value: usize,
    set_value: unsafe extern "system" fn(*mut c_void, *const PropKey, *const PropVariant) -> i32,
    commit: unsafe extern "system" fn(*mut c_void) -> i32,
}

/// Starts, once, the thread that keeps the chosen title and icons on our
/// window: the title also when something else sets the caption.
fn watch() {
    static ONCE: std::sync::Once = std::sync::Once::new();
    ONCE.call_once(|| {
        let title = custom_title().map(wide);
        let small = env_text("LARP_ICON_SMALL");
        let big = env_text("LARP_ICON_BIG");
        let bar = env_text("LARP_ICON_TASKBAR");
        if title.is_none() && small.is_none() && big.is_none() && bar.is_none() {
            return;
        }
        let _ = std::thread::Builder::new()
            .name("gimzzy-window".into())
            .spawn(move || keep(title, small, big, bar));
    });
}

fn send(hwnd: Hwnd, msg: u32, wparam: usize, lparam: isize) -> Option<usize> {
    let mut result = 0usize;
    // SAFETY: a window handle (a stale one fails), and a reply awaited 300 ms at most.
    let ok = unsafe { SendMessageTimeoutW(hwnd, msg, wparam, lparam, SMTO_ABORTIFHUNG, 300, &mut result) };
    (ok != 0).then_some(result)
}

/// This process's main windows: top-level, shown, not owned by another window and not tool
/// windows, whatever their class ("larp" for the engine's own window, the game's own class for
/// the window a title creates).
fn our_windows() -> Vec<Hwnd> {
    const GW_OWNER: u32 = 4;
    const GWL_EXSTYLE: i32 = -20;
    const WS_EX_TOOLWINDOW: isize = 0x80;
    let mut found = Vec::new();
    let mut after = 0;
    loop {
        // SAFETY: any class; top-level windows only.
        let hwnd = unsafe { FindWindowExW(0, after, std::ptr::null(), std::ptr::null()) };
        if hwnd == 0 {
            return found;
        }
        let mut pid = 0u32;
        // SAFETY: a window handle and a place for its process id.
        unsafe { GetWindowThreadProcessId(hwnd, &mut pid) };
        // SAFETY: plain queries on a window handle (a stale one reads as hidden).
        if pid == std::process::id()
            && unsafe { IsWindowVisible(hwnd) } != 0
            && unsafe { GetWindow(hwnd, GW_OWNER) } == 0
            && unsafe { GetWindowLongPtrW(hwnd, GWL_EXSTYLE) } & WS_EX_TOOLWINDOW == 0
        {
            found.push(hwnd);
        }
        after = hwnd;
    }
}

fn load_icon(path: &str, metric: i32, dpi: u32) -> isize {
    let file = wide(path);
    // SAFETY: plain system calls; a missing or bad file gives a null handle.
    unsafe {
        let size = GetSystemMetricsForDpi(metric, dpi).max(16);
        LoadImageW(0, file.as_ptr(), IMAGE_ICON, size, size, LR_LOADFROMFILE)
    }
}

fn keep(title: Option<Vec<u16>>, small: Option<String>, big: Option<String>, bar: Option<String>) {
    let mut icons: HashMap<(u32, bool), isize> = HashMap::new();
    let mut labelled: Vec<Hwnd> = Vec::new();
    loop {
        for hwnd in our_windows() {
            if let Some(text) = &title {
                let mut now = vec![0u16; 512];
                // SAFETY: a window handle and a buffer of that length (no message sent).
                let n = unsafe { InternalGetWindowText(hwnd, now.as_mut_ptr(), now.len() as i32) }.max(0) as usize;
                if now[..n] != text[..text.len() - 1] {
                    send(hwnd, WM_SETTEXT, 0, text.as_ptr() as isize);
                }
            }
            // SAFETY: a window handle.
            let dpi = unsafe { GetDpiForWindow(hwnd) }.max(96);
            for (path, which, metric) in [(&small, 0usize, SM_CXSMICON), (&big, 1usize, SM_CXICON)] {
                let Some(path) = path else { continue };
                let icon = *icons.entry((dpi, which == 1)).or_insert_with(|| load_icon(path, metric, dpi));
                if icon != 0 && send(hwnd, WM_GETICON, which, 0).is_some_and(|now| now as isize != icon) {
                    send(hwnd, WM_SETICON, which, icon);
                }
            }
            if let Some(path) = &bar
                && !labelled.contains(&hwnd)
            {
                taskbar(hwnd, path, custom_title());
                labelled.push(hwnd);
            }
        }
        std::thread::sleep(std::time::Duration::from_millis(500));
    }
}

/// The taskbar button's own identity and icon (Windows' AppUserModel
/// properties of the window).
fn taskbar(hwnd: Hwnd, icon: &str, title: Option<&str>) {
    const IID_PROPERTY_STORE: Guid = Guid(0x886D_8EEB, 0x8CF2, 0x4446, [0x8D, 0x02, 0xCD, 0xBA, 0x1D, 0xBD, 0xCF, 0x99]);
    let key = |pid| PropKey { fmtid: Guid(0x9F4C_2855, 0x9F79, 0x4B39, [0xA8, 0xD0, 0xE1, 0xD4, 0x2D, 0xE1, 0xD5, 0xF3]), pid };
    let id = env_text("LARP_APP_ID").unwrap_or_else(|| "GIMZZY.Game".to_owned());
    let relaunch = env_text("LARP_RELAUNCH").unwrap_or_default();
    let name = title.map(str::to_owned).unwrap_or_else(|| "GIMZZY".to_owned());
    let resource = format!("{icon},0");
    // SAFETY: COM on this thread, a window of ours, and strings alive across each call (the store copies them).
    unsafe {
        let _ = CoInitializeEx(std::ptr::null(), 2);
        let mut store: *mut c_void = std::ptr::null_mut();
        if SHGetPropertyStoreForWindow(hwnd, &IID_PROPERTY_STORE, &mut store) < 0 || store.is_null() {
            return;
        }
        let vtbl = &**(store as *mut *const PropertyStoreVtbl);
        let set = |pid: u32, text: &str| {
            if text.is_empty() {
                return;
            }
            let value = wide(text);
            let v = PropVariant { vt: 31, reserved: [0; 3], text: value.as_ptr(), pad: 0 };
            (vtbl.set_value)(store, &key(pid), &v);
        };
        set(5, &id);
        set(2, &relaunch);
        set(4, &name);
        set(3, &resource);
        (vtbl.commit)(store);
        (vtbl.release)(store);
    }
}
