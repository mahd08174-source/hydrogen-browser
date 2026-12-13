//! Windows-specific process scheduling tuned for minimum UI/render latency.

/// Elevates the Windows process priority class so GPU compositing,
/// input handling, and network I/O are scheduled ahead of background tasks.
pub fn boost_process_priority(high_priority: bool) {
    #[cfg(target_os = "windows")]
    unsafe {
        use windows_sys::Win32::System::Threading::{
            GetCurrentProcess, SetPriorityClass, ABOVE_NORMAL_PRIORITY_CLASS, HIGH_PRIORITY_CLASS,
        };
        let class = if high_priority {
            HIGH_PRIORITY_CLASS
        } else {
            ABOVE_NORMAL_PRIORITY_CLASS
        };
        let _ = SetPriorityClass(GetCurrentProcess(), class);
    }
    #[cfg(not(target_os = "windows"))]
    let _ = high_priority;
}
