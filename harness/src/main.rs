//! Test of the GIMZZY runtime module (fixes/files/gimzzy.rs, compiled unchanged) on a real window.
//! A top-level window of class "larp" (the engine's class) is opened the way the engine opens it;
//! the environment comes from the launcher (`GIMZZY Launcher.exe --custom-dump`), so the whole path
//! launcher -> environment -> engine module -> window is checked.
//!
//! gimzzy-window-test.exe <dump file> [--senza]   (--senza: no customization, the build's own caption)
#![allow(non_snake_case, clippy::upper_case_acronyms)]

#[path = "../../fixes/files/gimzzy.rs"]
mod gimzzy;

use std::ffi::c_void;

type Hwnd = isize;

#[repr(C)]
struct WndClass {
    style: u32,
    proc_: unsafe extern "system" fn(Hwnd, u32, usize, isize) -> isize,
    cls_extra: i32,
    wnd_extra: i32,
    instance: isize,
    icon: isize,
    cursor: isize,
    brush: isize,
    menu: *const u16,
    class: *const u16,
}
#[repr(C)]
struct IconInfo {
    is_icon: i32,
    x: u32,
    y: u32,
    mask: isize,
    color: isize,
}
#[repr(C)]
struct Bitmap {
    kind: i32,
    width: i32,
    height: i32,
    stride: i32,
    planes: u16,
    bits_pixel: u16,
    bits: *mut c_void,
}
#[repr(C)]
struct BitmapInfoHeader {
    size: u32,
    width: i32,
    height: i32,
    planes: u16,
    bit_count: u16,
    compression: u32,
    size_image: u32,
    xppm: i32,
    yppm: i32,
    clr_used: u32,
    clr_important: u32,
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
    value: [usize; 2],
}
#[repr(C)]
struct PropertyStoreVtbl {
    query_interface: usize,
    add_ref: usize,
    release: unsafe extern "system" fn(*mut c_void) -> u32,
    get_count: usize,
    get_at: usize,
    get_value: unsafe extern "system" fn(*mut c_void, *const PropKey, *mut PropVariant) -> i32,
    set_value: usize,
    commit: usize,
}

#[link(name = "user32")]
unsafe extern "system" {
    fn RegisterClassW(class: *const WndClass) -> u16;
    fn CreateWindowExW(ex: u32, class: *const u16, title: *const u16, style: u32, x: i32, y: i32, w: i32, h: i32, parent: Hwnd, menu: isize, inst: isize, param: *const c_void) -> Hwnd;
    fn DefWindowProcW(hwnd: Hwnd, msg: u32, wparam: usize, lparam: isize) -> isize;
    fn GetMessageW(msg: *mut [u8; 64], hwnd: Hwnd, min: u32, max: u32) -> i32;
    fn TranslateMessage(msg: *const [u8; 64]) -> i32;
    fn DispatchMessageW(msg: *const [u8; 64]) -> isize;
    fn PostQuitMessage(code: i32);
    fn PostMessageW(hwnd: Hwnd, msg: u32, wparam: usize, lparam: isize) -> i32;
    fn ShowWindow(hwnd: Hwnd, cmd: i32) -> i32;
    fn SetWindowTextW(hwnd: Hwnd, text: *const u16) -> i32;
    fn InternalGetWindowText(hwnd: Hwnd, text: *mut u16, max: i32) -> i32;
    fn SendMessageW(hwnd: Hwnd, msg: u32, wparam: usize, lparam: isize) -> isize;
    fn GetIconInfo(icon: isize, info: *mut IconInfo) -> i32;
    fn GetDpiForWindow(hwnd: Hwnd) -> u32;
    fn GetSystemMetricsForDpi(index: i32, dpi: u32) -> i32;
    fn LoadImageW(instance: isize, name: *const u16, kind: u32, cx: i32, cy: i32, flags: u32) -> isize;
    fn GetDC(hwnd: Hwnd) -> isize;
    fn ReleaseDC(hwnd: Hwnd, dc: isize) -> i32;
    fn SetProcessDpiAwarenessContext(ctx: isize) -> i32;
}
#[link(name = "gdi32")]
unsafe extern "system" {
    fn GetObjectW(obj: isize, size: i32, out: *mut c_void) -> i32;
    fn GetDIBits(dc: isize, bmp: isize, start: u32, lines: u32, bits: *mut c_void, info: *mut BitmapInfoHeader, usage: u32) -> i32;
    fn DeleteObject(obj: isize) -> i32;
}
#[link(name = "kernel32")]
unsafe extern "system" {
    fn GetModuleHandleW(name: *const u16) -> isize;
}
#[link(name = "shell32")]
unsafe extern "system" {
    fn SHGetPropertyStoreForWindow(hwnd: Hwnd, iid: *const Guid, out: *mut *mut c_void) -> i32;
}
#[link(name = "ole32")]
unsafe extern "system" {
    fn CoInitializeEx(reserved: *const c_void, flags: u32) -> i32;
    fn PropVariantClear(v: *mut PropVariant) -> i32;
}

const WM_DESTROY: u32 = 0x0002;
const WM_CLOSE: u32 = 0x0010;
const WM_GETICON: u32 = 0x007F;

fn wide(text: &str) -> Vec<u16> {
    text.encode_utf16().chain(std::iter::once(0)).collect()
}

unsafe extern "system" fn wndproc(hwnd: Hwnd, msg: u32, wparam: usize, lparam: isize) -> isize {
    // SAFETY: the system's own window procedure arguments.
    unsafe {
        if msg == WM_DESTROY {
            PostQuitMessage(0);
            return 0;
        }
        DefWindowProcW(hwnd, msg, wparam, lparam)
    }
}

fn caption(hwnd: Hwnd) -> String {
    let mut buf = vec![0u16; 512];
    // SAFETY: a window handle and a buffer of that length.
    let n = unsafe { InternalGetWindowText(hwnd, buf.as_mut_ptr(), buf.len() as i32) }.max(0) as usize;
    String::from_utf16_lossy(&buf[..n])
}

/// Size and 32-bit pixels of an icon's colour image.
fn icon_pixels(icon: isize) -> Option<(i32, Vec<u8>)> {
    // SAFETY: an icon handle; the bitmaps it hands out are deleted here.
    unsafe {
        let mut info = std::mem::zeroed::<IconInfo>();
        if icon == 0 || GetIconInfo(icon, &mut info) == 0 {
            return None;
        }
        let mut bm = std::mem::zeroed::<Bitmap>();
        GetObjectW(info.color, std::mem::size_of::<Bitmap>() as i32, &mut bm as *mut _ as *mut c_void);
        let mut hdr = BitmapInfoHeader { size: 40, width: bm.width, height: -bm.height, planes: 1, bit_count: 32, compression: 0, size_image: 0, xppm: 0, yppm: 0, clr_used: 0, clr_important: 0 };
        let mut px = vec![0u8; (bm.width * bm.height * 4) as usize];
        let dc = GetDC(0);
        GetDIBits(dc, info.color, 0, bm.height as u32, px.as_mut_ptr() as *mut c_void, &mut hdr, 0);
        ReleaseDC(0, dc);
        DeleteObject(info.color);
        DeleteObject(info.mask);
        Some((bm.width, px))
    }
}

fn window_prop(hwnd: Hwnd, pid: u32) -> Option<String> {
    let iid = Guid(0x886D_8EEB, 0x8CF2, 0x4446, [0x8D, 0x02, 0xCD, 0xBA, 0x1D, 0xBD, 0xCF, 0x99]);
    let key = PropKey { fmtid: Guid(0x9F4C_2855, 0x9F79, 0x4B39, [0xA8, 0xD0, 0xE1, 0xD4, 0x2D, 0xE1, 0xD5, 0xF3]), pid };
    // SAFETY: COM on this thread, the window's property store, released after reading one value.
    unsafe {
        let _ = CoInitializeEx(std::ptr::null(), 2);
        let mut store: *mut c_void = std::ptr::null_mut();
        if SHGetPropertyStoreForWindow(hwnd, &iid, &mut store) < 0 || store.is_null() {
            return None;
        }
        let vtbl = &**(store as *mut *const PropertyStoreVtbl);
        let mut v = PropVariant { vt: 0, reserved: [0; 3], value: [0; 2] };
        let mut out = None;
        if (vtbl.get_value)(store, &key, &mut v) >= 0 && v.vt == 31 && v.value[0] != 0 {
            let p = v.value[0] as *const u16;
            let mut n = 0;
            while *p.add(n) != 0 {
                n += 1;
            }
            out = Some(String::from_utf16_lossy(std::slice::from_raw_parts(p, n)));
        }
        PropVariantClear(&mut v);
        (vtbl.release)(store);
        out
    }
}

fn main() {
    let args: Vec<String> = std::env::args().collect();
    let plain = args.iter().any(|a| a == "--senza");
    // The environment the launcher gives the engine.
    if let Some(dump) = args.get(1).filter(|a| !a.starts_with("--")) {
        let text = std::fs::read_to_string(dump).expect("dump file");
        for line in text.lines() {
            if let Some(kv) = line.strip_prefix("env ")
                && let Some((k, v)) = kv.split_once('=')
                && !plain
            {
                // SAFETY: single-threaded at this point, before any other thread starts.
                unsafe { std::env::set_var(k, v) };
            }
        }
    }
    let want_title = std::env::var("LARP_WINDOW_TITLE").ok();
    let small_file = std::env::var("LARP_ICON_SMALL").ok();
    let big_file = std::env::var("LARP_ICON_BIG").ok();
    let app_id = std::env::var("LARP_APP_ID").ok();
    let bar_file = std::env::var("LARP_ICON_TASKBAR").ok();

    // SAFETY: plain window creation on this thread.
    let hwnd = unsafe {
        SetProcessDpiAwarenessContext(-4); // per-monitor v2, like the engine
        let class = wide("larp");
        let inst = GetModuleHandleW(std::ptr::null());
        let wc = WndClass { style: 0, proc_: wndproc, cls_extra: 0, wnd_extra: 0, instance: inst, icon: 0, cursor: 0, brush: 6, menu: std::ptr::null(), class: class.as_ptr() };
        RegisterClassW(&wc);
        let default = wide("Americas | larp | 0 FPS");
        let title = gimzzy::initial_title(windows::core::PCWSTR(default.as_ptr()));
        let h = CreateWindowExW(0, class.as_ptr(), title.0, 0x10CF_0000, 200, 200, 640, 360, 0, 0, inst, std::ptr::null());
        ShowWindow(h, 5);
        h
    };

    let checker = std::thread::spawn(move || {
        let mut failed = 0;
        let mut ok = |cond: bool, name: &str, detail: String| {
            println!("{}  {}  [{}]", if cond { "PASS" } else { "FAIL" }, name, detail);
            if !cond {
                failed += 1;
            }
        };
        std::thread::sleep(std::time::Duration::from_millis(1500));
        let expect = want_title.clone().unwrap_or_else(|| "Americas | larp | 0 FPS".into());
        ok(caption(hwnd) == expect, "titolo iniziale della finestra", caption(hwnd));
        // The engine's own caption updates (FPS) go through gimzzy::caption.
        let engine_text = wide(&gimzzy::caption("Americas | larp | 60 FPS".into()));
        // SAFETY: our window, a NUL-terminated text.
        unsafe { SetWindowTextW(hwnd, engine_text.as_ptr()) };
        let expect_fps = want_title.clone().unwrap_or_else(|| "Americas | larp | 60 FPS".into());
        ok(caption(hwnd) == expect_fps, "titolo invariato agli aggiornamenti FPS del motore", caption(hwnd));
        // Anything else changing the caption: put back within a second.
        let other = wide("Americas | larp | 61 FPS");
        // SAFETY: as above.
        unsafe { SetWindowTextW(hwnd, other.as_ptr()) };
        std::thread::sleep(std::time::Duration::from_millis(1200));
        let expect_other = want_title.clone().unwrap_or_else(|| "Americas | larp | 61 FPS".into());
        ok(caption(hwnd) == expect_other, "titolo ripristinato se cambiato da altro codice", caption(hwnd));

        // SAFETY: our window.
        let dpi = unsafe { GetDpiForWindow(hwnd) };
        for (which, metric, file, name) in [(0usize, 49, &small_file, "icona piccola (barra del titolo)"), (1usize, 11, &big_file, "icona grande (Alt+Tab)")] {
            // SAFETY: a window message to our window.
            let icon = unsafe { SendMessageW(hwnd, WM_GETICON, which, 0) };
            match file {
                None => ok(icon == 0, name, "nessuna icona personalizzata".into()),
                Some(f) => {
                    // SAFETY: plain system calls.
                    let size = unsafe { GetSystemMetricsForDpi(metric, dpi) };
                    let want = unsafe { LoadImageW(0, wide(f).as_ptr(), 1, size, size, 0x10) };
                    let got = icon_pixels(icon);
                    let exp = icon_pixels(want);
                    ok(got.is_some() && got == exp, name, format!("{} px a {} dpi, stessa immagine del file: {}", got.as_ref().map_or(0, |g| g.0), dpi, got.is_some() && got == exp));
                }
            }
        }
        let id = window_prop(hwnd, 5);
        let res = window_prop(hwnd, 3);
        match (&app_id, &bar_file) {
            (Some(a), Some(b)) => {
                ok(id.as_deref() == Some(a.as_str()), "identità propria nella barra delle applicazioni", format!("{id:?}"));
                ok(res.as_deref() == Some(format!("{b},0").as_str()), "icona della barra delle applicazioni", format!("{res:?}"));
                ok(window_prop(hwnd, 4).as_deref() == want_title.as_deref(), "nome del pulsante nella barra", format!("{:?}", window_prop(hwnd, 4)));
            }
            _ => ok(id.is_none(), "nessuna identità personalizzata", format!("{id:?}")),
        }
        if std::env::var("GIMZZY_TEST_HOLD").is_ok() {
            std::thread::sleep(std::time::Duration::from_secs(20));
        }
        // SAFETY: our window.
        unsafe { PostMessageW(hwnd, WM_CLOSE, 0, 0) };
        failed
    });

    let mut msg = [0u8; 64];
    // SAFETY: the usual message loop.
    unsafe {
        while GetMessageW(&mut msg, 0, 0, 0) > 0 {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
    }
    let failed = checker.join().unwrap_or(99);
    println!("RISULTATO: {}", if failed == 0 { "tutto superato".to_string() } else { format!("{failed} falliti") });
    std::process::exit(failed);
}
