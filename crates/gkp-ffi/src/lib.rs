//! The C ABI of the engine.
//!
//! The caller lends the input for the duration of a call. Every buffer the engine returns, also with an error,
//! goes back through [`gkp_engine_free`] exactly once.
use std::panic::{AssertUnwindSafe, catch_unwind};

/// Changes with every incompatible change of this file.
pub const ABI_VERSION: u32 = 1;

pub const OK: i32 = 0;
/// The request is invalid; the buffer holds the message as UTF-8.
pub const INVALID: i32 = 1;
/// The engine failed; the buffer holds the message as UTF-8. Other calls are not affected.
pub const FAILED: i32 = 2;

#[repr(C)]
pub struct Buffer {
    pub data: *mut u8,
    pub len: usize,
}

impl From<Vec<u8>> for Buffer {
    fn from(bytes: Vec<u8>) -> Self {
        let bytes = Box::leak(bytes.into_boxed_slice());
        Self { data: bytes.as_mut_ptr(), len: bytes.len() }
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn gkp_engine_abi_version() -> u32 {
    ABI_VERSION
}

#[unsafe(no_mangle)]
pub extern "C" fn gkp_engine_rules_version() -> Buffer {
    gkp_core::RULES_VERSION.as_bytes().to_vec().into()
}

/// Runs `operation` on a JSON `request`.
///
/// # Safety
/// Both inputs point to as many readable bytes as their length says, and `output` to a writable [`Buffer`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn gkp_engine_call(
    operation: *const u8,
    operation_len: usize,
    request: *const u8,
    request_len: usize,
    output: *mut Buffer,
) -> i32 {
    if output.is_null() {
        return FAILED;
    }
    let result = catch_unwind(AssertUnwindSafe(|| {
        // SAFETY: the caller guarantees both ranges.
        let (operation, request) = unsafe { (bytes(operation, operation_len), bytes(request, request_len)) };
        let operation = std::str::from_utf8(operation).map_err(|e| e.to_string())?;
        gkp_core::call(operation, request).map_err(|e| e.0)
    }));
    let (status, answer) = match result {
        Ok(Ok(answer)) => (OK, answer),
        Ok(Err(message)) => (INVALID, message.into_bytes()),
        Err(_) => (FAILED, b"the engine panicked".to_vec()),
    };
    // SAFETY: not null, and the caller guarantees that it is writable. `write` does not read the old value.
    unsafe { output.write(answer.into()) };
    status
}

/// # Safety
/// `buffer` came from this library and was not freed before.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn gkp_engine_free(buffer: Buffer) {
    if !buffer.data.is_null() {
        // SAFETY: `Buffer::from` leaked exactly this boxed slice.
        drop(unsafe { Box::from_raw(std::ptr::slice_from_raw_parts_mut(buffer.data, buffer.len)) });
    }
}

/// # Safety
/// `data` points to `len` readable bytes, or `len` is 0.
unsafe fn bytes<'a>(data: *const u8, len: usize) -> &'a [u8] {
    if len == 0 || data.is_null() {
        return &[];
    }
    // SAFETY: see above.
    unsafe { std::slice::from_raw_parts(data, len) }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn call(operation: &str, request: &[u8]) -> (i32, String) {
        let mut buffer = Buffer { data: std::ptr::null_mut(), len: 0 };
        // SAFETY: the ranges are those of live slices, and the buffer is freed once after it was copied.
        unsafe {
            let status = gkp_engine_call(operation.as_ptr(), operation.len(), request.as_ptr(), request.len(), &mut buffer);
            let text = String::from_utf8(bytes(buffer.data, buffer.len).to_vec()).unwrap();
            gkp_engine_free(buffer);
            (status, text)
        }
    }

    #[test]
    fn answers_and_reports_errors_with_a_buffer() {
        let (status, answer) = call("keys", r#"{"items":[{"texts":["Café"]}]}"#.as_bytes());
        assert_eq!((status, answer.as_str()), (OK, r#"{"items":[{"keys":["cafe"]}]}"#));
        assert_eq!(call("keys", b"{").0, INVALID);
        assert_eq!(call("keys", b"").0, INVALID);
        assert_eq!(call("unknown", b"{}"), (INVALID, "unknown operation 'unknown'".into()));
    }

    #[test]
    fn an_empty_buffer_can_be_freed() {
        // SAFETY: a null buffer owns nothing; an empty one came from `Buffer::from`.
        unsafe {
            gkp_engine_free(Buffer { data: std::ptr::null_mut(), len: 0 });
            gkp_engine_free(Vec::new().into());
        }
    }
}
