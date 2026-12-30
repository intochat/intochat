// All `pub extern "C" fn` entry points validate raw pointers for null before dereferencing.
#![allow(clippy::not_unsafe_ptr_arg_deref)]

pub mod blobs;
pub mod iroh_node;
pub mod mls;

use std::alloc::{Layout, alloc, dealloc};

#[unsafe(no_mangle)]
pub extern "C" fn ic_net_alloc(size: i32) -> *mut u8 {
    if size <= 0 {
        return std::ptr::null_mut();
    }
    let Ok(layout) = Layout::from_size_align(size as usize, 1) else {
        return std::ptr::null_mut();
    };
    unsafe { alloc(layout) }
}

#[unsafe(no_mangle)]
pub extern "C" fn ic_net_free(ptr: *mut u8, size: i32) {
    if ptr.is_null() || size <= 0 {
        return;
    }
    if let Ok(layout) = Layout::from_size_align(size as usize, 1) {
        unsafe { dealloc(ptr, layout) };
    }
}

pub(crate) fn copy_bytes_to_out(src: &[u8], out_buf: *mut u8, out_cap: i32) -> i32 {
    if out_buf.is_null() || out_cap < 0 {
        return -1;
    }
    if src.len() > out_cap as usize {
        return -(src.len() as i32);
    }
    unsafe {
        std::ptr::copy_nonoverlapping(src.as_ptr(), out_buf, src.len());
    }
    src.len() as i32
}

pub(crate) fn read_c_str(ptr: *const std::ffi::c_char) -> String {
    if ptr.is_null() {
        return String::new();
    }
    unsafe { std::ffi::CStr::from_ptr(ptr) }
        .to_string_lossy()
        .into_owned()
}
