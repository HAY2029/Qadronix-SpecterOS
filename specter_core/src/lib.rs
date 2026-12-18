use jni::objects::JObject;
use jni::sys::{jfloat, jint, jlong, jstring, jfloatArray};
use jni::JNIEnv;
use std::sync::{Mutex, OnceLock};

struct OneEuroFilter {
    value: f32,
    derivative: f32,
    previous_time: i64,
    initialized: bool,
}

impl OneEuroFilter {
    fn new() -> Self {
        Self { value: 0.0, derivative: 0.0, previous_time: 0, initialized: false }
    }

    fn filter(&mut self, input: f32, time_ms: i64) -> f32 {
        if !input.is_finite() {
            return if self.initialized { self.value } else { 0.0 };
        }
        if !self.initialized {
            self.value = input;
            self.previous_time = time_ms;
            self.initialized = true;
            return input;
        }
        let monotonic_time = time_ms.max(self.previous_time);
        let delta = (monotonic_time.saturating_sub(self.previous_time).max(1) as f32 / 1000.0).min(0.2);
        let raw_derivative = (input - self.value) / delta;
        if !raw_derivative.is_finite() {
            return self.value;
        }
        let next_derivative = self.derivative + alpha(delta, 1.0) * (raw_derivative - self.derivative);
        let cutoff = 1.2 + 0.035 * next_derivative.abs();
        let next_value = self.value + alpha(delta, cutoff) * (input - self.value);
        if !next_derivative.is_finite() || !next_value.is_finite() {
            return self.value;
        }
        self.derivative = next_derivative;
        self.value = next_value;
        self.previous_time = monotonic_time;
        self.value
    }
}

fn alpha(delta: f32, cutoff: f32) -> f32 {
    if !delta.is_finite() || !cutoff.is_finite() || delta <= 0.0 || cutoff <= 0.0 {
        return 0.0;
    }
    let tau = 1.0 / (2.0 * std::f32::consts::PI * cutoff);
    1.0 / (1.0 + tau / delta)
}

#[derive(Default)]
struct GestureMachine {
    active: bool,
    candidate: Option<(bool, i64)>,
    started_at: i64,
    previous_x: f32,
    previous_y: f32,
}

impl GestureMachine {
    fn update(&mut self, x: f32, y: f32, pinch_ratio: f32, now: i64, hold_ms: i64) -> &'static str {
        if !x.is_finite() || !y.is_finite() || !pinch_ratio.is_finite() {
            return "HOVER";
        }
        let hold_ms = hold_ms.max(0);
        let target = if self.active { pinch_ratio < 0.44 } else { pinch_ratio < 0.32 };
        if target != self.active {
            match self.candidate {
                Some((candidate, since)) if candidate == target && now.saturating_sub(since) >= 100 => {
                    self.active = target;
                    self.candidate = None;
                    if target {
                        self.started_at = now;
                        self.previous_x = x;
                        self.previous_y = y;
                        return "PINCH_TAP";
                    }
                    return "RELEASE";
                }
                Some((candidate, _)) if candidate == target => return "HOVER",
                _ => {
                    self.candidate = Some((target, now));
                    return "HOVER";
                }
            }
        }
        self.candidate = None;
        if !self.active {
            return "HOVER";
        }
        let delta_x = (x - self.previous_x).abs();
        let delta_y = (y - self.previous_y).abs();
        self.previous_x = x;
        self.previous_y = y;
        if now.saturating_sub(self.started_at) >= hold_ms {
            if delta_y > 0.012 && delta_y > delta_x * 1.5 { "SCROLL" } else { "DRAG" }
        } else {
            "HOVER"
        }
    }
}

struct CoreState {
    x_filter: OneEuroFilter,
    y_filter: OneEuroFilter,
    gesture: GestureMachine,
    rotation_yaw: f32,
    rotation_pitch: f32,
    rotation_initialized: bool,
    target_fps: f32,
    thermal_updated_at: i64,
}

impl Default for CoreState {
    fn default() -> Self {
        Self {
            x_filter: OneEuroFilter::new(),
            y_filter: OneEuroFilter::new(),
            gesture: GestureMachine::default(),
            rotation_yaw: 0.0,
            rotation_pitch: 0.0,
            rotation_initialized: false,
            target_fps: 60.0,
            thermal_updated_at: 0,
        }
    }
}

static CORE: OnceLock<Mutex<CoreState>> = OnceLock::new();

fn core() -> std::sync::MutexGuard<'static, CoreState> {
    CORE.get_or_init(|| Mutex::new(CoreState::default()))
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
}

#[no_mangle]
pub extern "system" fn Java_com_qadronix_specteros_core_SpecterRustCore_nativeReset(
    _env: JNIEnv<'_>,
    _this: JObject<'_>,
) {
    *core() = CoreState::default();
}

#[no_mangle]
pub extern "system" fn Java_com_qadronix_specteros_core_SpecterRustCore_nativeResetGesture(
    _env: JNIEnv<'_>,
    _this: JObject<'_>,
) {
    core().gesture = GestureMachine::default();
}

#[no_mangle]
pub extern "system" fn Java_com_qadronix_specteros_core_SpecterRustCore_nativeFilterPoint(
    env: JNIEnv<'_>,
    _this: JObject<'_>,
    x: jfloat,
    y: jfloat,
    timestamp_ms: jlong,
) -> jfloatArray {
    let mut state = core();
    let values = [
        state.x_filter.filter(x, timestamp_ms),
        state.y_filter.filter(y, timestamp_ms),
    ];
    match env.new_float_array(2) {
        Ok(array) => {
            if env.set_float_array_region(&array, 0, &values).is_ok() { array.into_raw() } else { std::ptr::null_mut() }
        }
        Err(_) => std::ptr::null_mut(),
    }
}

#[no_mangle]
pub extern "system" fn Java_com_qadronix_specteros_core_SpecterRustCore_nativeGesture(
    env: JNIEnv<'_>,
    _this: JObject<'_>,
    x: jfloat,
    y: jfloat,
    pinch_ratio: jfloat,
    timestamp_ms: jlong,
    hold_ms: jlong,
) -> jstring {
    let event = core().gesture.update(x, y, pinch_ratio, timestamp_ms, hold_ms);
    env.new_string(event).map(|value| value.into_raw()).unwrap_or(std::ptr::null_mut())
}

#[no_mangle]
pub extern "system" fn Java_com_qadronix_specteros_core_SpecterRustCore_nativeGestureState(
    _env: JNIEnv<'_>,
    _this: JObject<'_>,
) -> jint {
    if core().gesture.active { 1 } else { 0 }
}

#[no_mangle]
pub extern "system" fn Java_com_qadronix_specteros_core_SpecterRustCore_nativeSmoothRotation(
    env: JNIEnv<'_>,
    _this: JObject<'_>,
    yaw_delta: jfloat,
    pitch_delta: jfloat,
) -> jfloatArray {
    let mut state = core();
    if !yaw_delta.is_finite() || !pitch_delta.is_finite() {
        let values = [state.rotation_yaw, state.rotation_pitch];
        return match env.new_float_array(2) {
            Ok(array) => if env.set_float_array_region(&array, 0, &values).is_ok() { array.into_raw() } else { std::ptr::null_mut() },
            Err(_) => std::ptr::null_mut(),
        };
    }
    if !state.rotation_initialized {
        state.rotation_yaw = yaw_delta;
        state.rotation_pitch = pitch_delta;
        state.rotation_initialized = true;
    } else {
        state.rotation_yaw += 0.12 * (yaw_delta - state.rotation_yaw);
        state.rotation_pitch += 0.12 * (pitch_delta - state.rotation_pitch);
    }
    let values = [state.rotation_yaw, state.rotation_pitch];
    match env.new_float_array(2) {
        Ok(array) => {
            if env.set_float_array_region(&array, 0, &values).is_ok() { array.into_raw() } else { std::ptr::null_mut() }
        }
        Err(_) => std::ptr::null_mut(),
    }
}

#[no_mangle]
pub extern "system" fn Java_com_qadronix_specteros_core_SpecterRustCore_nativeThermalTargetFps(
    _env: JNIEnv<'_>,
    _this: JObject<'_>,
    cpu_temp_c: jfloat,
    frame_time_ms: jfloat,
    timestamp_ms: jlong,
) -> jint {
    let mut state = core();
    let cap = if !cpu_temp_c.is_finite() || !frame_time_ms.is_finite() { 24.0 }
        else if cpu_temp_c >= 45.0 || frame_time_ms >= 35.0 { 24.0 }
        else if cpu_temp_c >= 42.0 || frame_time_ms >= 28.0 { 30.0 }
        else if cpu_temp_c >= 39.0 || frame_time_ms >= 22.0 { 40.0 }
        else if cpu_temp_c >= 37.0 || frame_time_ms >= 18.0 { 50.0 }
        else { 60.0 };
    if cap < state.target_fps {
        state.target_fps = cap;
    } else {
        let elapsed = if state.thermal_updated_at == 0 { 0.0 }
            else { (timestamp_ms.saturating_sub(state.thermal_updated_at).max(0) as f32 / 1000.0).min(1.0) };
        state.target_fps = (state.target_fps + elapsed * 5.0).min(cap);
    }
    state.thermal_updated_at = timestamp_ms;
    state.target_fps.round() as jint
}

#[cfg(test)]
mod tests {
    use super::{GestureMachine, OneEuroFilter};

    #[test]
    fn one_euro_filter_tracks_slow_motion_and_reduces_fast_motion_lag() {
        let mut filter = OneEuroFilter::new();
        assert_eq!(filter.filter(0.0, 0), 0.0);
        let slow = filter.filter(0.1, 100);
        assert!(slow > 0.0 && slow < 0.1);
        let fast = filter.filter(1.0, 110);
        assert!(fast > slow);
    }

    #[test]
    fn non_finite_filter_input_does_not_poison_filter_state() {
        let mut filter = OneEuroFilter::new();
        assert_eq!(filter.filter(0.25, 10), 0.25);
        assert_eq!(filter.filter(f32::NAN, 20), 0.25);
        assert_eq!(filter.filter(f32::INFINITY, 30), 0.25);
        assert!(filter.filter(0.5, 40).is_finite());
    }

    #[test]
    fn extreme_finite_filter_input_does_not_corrupt_state() {
        let mut filter = OneEuroFilter::new();
        filter.filter(0.0, 0);
        let _ = filter.filter(f32::MAX, 1);
        assert!(filter.filter(0.25, 2).is_finite());
        assert!(filter.value.is_finite());
        assert!(filter.derivative.is_finite());
    }

    #[test]
    fn backwards_timestamps_do_not_reverse_filter_time() {
        let mut filter = OneEuroFilter::new();
        filter.filter(0.0, 100);
        filter.filter(0.5, 50);
        assert_eq!(filter.previous_time, 100);
        assert!(filter.filter(0.75, 110).is_finite());
    }

    #[test]
    fn invalid_gesture_input_is_ignored() {
        let mut gesture = GestureMachine::default();
        assert_eq!(gesture.update(f32::NAN, 0.5, 0.2, 0, 280), "HOVER");
        assert!(!gesture.active);
        assert_eq!(gesture.update(0.5, 0.5, 0.2, 10, 280), "HOVER");
        assert_eq!(gesture.update(0.5, 0.5, 0.2, 110, 280), "PINCH_TAP");
    }

    #[test]
    fn pinch_state_honors_hysteresis_debounce_and_hold() {
        let mut gesture = GestureMachine::default();
        assert_eq!(gesture.update(0.5, 0.5, 0.31, 0, 280), "HOVER");
        assert_eq!(gesture.update(0.5, 0.5, 0.31, 100, 280), "PINCH_TAP");
        assert_eq!(gesture.update(0.5, 0.5, 0.40, 250, 280), "HOVER");
        assert_eq!(gesture.update(0.5, 0.5, 0.40, 400, 280), "DRAG");
        assert_eq!(gesture.update(0.5, 0.54, 0.40, 410, 280), "SCROLL");
        assert_eq!(gesture.update(0.5, 0.54, 0.45, 420, 280), "HOVER");
        assert_eq!(gesture.update(0.5, 0.54, 0.45, 520, 280), "RELEASE");
    }
}