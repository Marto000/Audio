// Single owner, 48 kHz mono float PCM. Recreate on discontinuity or device change.
#include <cmath>
#include <optional>
#include "api/environment/environment_factory.h"
#include "modules/audio_processing/aec3/echo_canceller3.h"
#include "modules/audio_processing/audio_buffer.h"

namespace {
constexpr int kRate = 48000;
constexpr int kFrames = kRate / 100;
using Frame = float[kFrames];
struct Session {
  webrtc::Environment env = webrtc::CreateEnvironment();
  webrtc::StreamConfig format{kRate, 1};
  webrtc::AudioBuffer playback{kRate, 1, kRate, 1, kRate, 1};
  webrtc::AudioBuffer capture{kRate, 1, kRate, 1, kRate, 1};
  webrtc::EchoCanceller3 aec{env, webrtc::EchoCanceller3Config{}, std::nullopt,
                              nullptr, kRate, 1, 1};
};
}

extern "C" __declspec(dllexport) void* ac_aec_create() {
  return new Session;
}

extern "C" __declspec(dllexport) void ac_aec_free(void* handle) {
  delete static_cast<Session*>(handle);
}

extern "C" __declspec(dllexport) int ac_aec_process(void* handle, const Frame* render,
    const Frame* mic, Frame* output, int frames, int buffer_delay_ms) {
  if (!handle || !render || !mic || !output || frames != kFrames ||
      buffer_delay_ms < 0 || buffer_delay_ms > 250) return -1;
  for (const Frame* buffer : {render, mic}) {
    for (float sample : *buffer) {
      if (!std::isfinite(sample) || std::abs(sample) > 1) return -2;
    }
  }
  const float* render_data = *render;
  const float* mic_data = *mic;
  float* output_data = *output;
  auto& s = *static_cast<Session*>(handle);
  s.playback.CopyFrom(&render_data, s.format);
  s.playback.SplitIntoFrequencyBands();
  s.aec.AnalyzeRender(&s.playback);
  s.capture.CopyFrom(&mic_data, s.format);
  s.aec.AnalyzeCapture(&s.capture);
  s.capture.SplitIntoFrequencyBands();
  s.aec.SetAudioBufferDelay(buffer_delay_ms);
  s.aec.ProcessCapture(&s.capture, false);
  s.capture.MergeFrequencyBands();
  s.capture.CopyTo(s.format, &output_data);
  for (float sample : *output) {
    if (!std::isfinite(sample)) return -3;
  }
  return 0;
}
