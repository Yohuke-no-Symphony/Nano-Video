// SPDX-License-Identifier: GPL-3.0-only
// Adapted for NanoVideo from AegiNext audio/Tests/audio_tests.cpp at dc09609d4965.
#include "audio_output_timeline.h"
#include "core_audio_clock_continuity.h"
#include <stdexcept>

static void require(bool condition, const char *message)
{
    if (!condition) { throw std::runtime_error(message); }
}
int main()
{
    AudioOutputTimeline timeline;
    using namespace std::chrono_literals;
    const CoreAudioClockContinuity::Clock::time_point start{};
    CoreAudioClockContinuity queue_clock(1024, 48000);
    queue_clock.begin_run(start);
    require(queue_clock.can_wait_for_timestamp(true, false, start), "A new queue may not yet have a hardware timestamp");
    require(queue_clock.observe(-1, true, start) == CoreAudioClockObservation::WAITING, "A new queue waits for a future start without observing negative PCM");
    require(queue_clock.observe(0, true, start) == CoreAudioClockObservation::WAITING, "A new queue waits until the sample clock advances");
    require(queue_clock.observe(0, true, start + 1s) == CoreAudioClockObservation::WAITING, "Cold starts may need more than one second");
    require(queue_clock.observe(-1, true, start + 3s) == CoreAudioClockObservation::INVALID, "A negative initial timestamp cannot outlive startup grace");
    require(queue_clock.observe(0, true, start + 3s) == CoreAudioClockObservation::INVALID, "A clock that never starts must expire");
    require(!queue_clock.can_wait_for_timestamp(true, false, start + 3s), "Missing timestamps must also expire");
    require(queue_clock.observe(100, true, start + 4s) == CoreAudioClockObservation::ACCEPTED, "Initial advancing sample");
    require(queue_clock.observe(150, true, start + 4s) == CoreAudioClockObservation::ACCEPTED, "Monotonic timestamps on the same route are accepted");
    require(!queue_clock.can_wait_for_timestamp(true, false, start + 4s), "A running observed clock cannot hide a missing timestamp");
    require(queue_clock.can_wait_for_timestamp(true, true, start + 4s), "A paused queue may lack a running timestamp");

    const auto resume = start + 5s;
    queue_clock.begin_run(resume);
    require(queue_clock.can_wait_for_timestamp(true, false, resume), "Resume waits for the queue to restart");
    require(queue_clock.observe(149, true, resume) == CoreAudioClockObservation::WAITING, "Resume holds an initial stale sample");
    require(queue_clock.observe(150, true, resume) == CoreAudioClockObservation::WAITING, "An unchanged resume timestamp does not end startup grace");
    require(queue_clock.observe(149, true, resume + 3s) == CoreAudioClockObservation::INVALID, "A stale resume timestamp expires");
    require(queue_clock.observe(150, true, resume + 3s) == CoreAudioClockObservation::INVALID, "An unchanged resume timestamp expires");
    require(queue_clock.observe(151, true, resume + 3s) == CoreAudioClockObservation::ACCEPTED, "Resume retains the previous sample origin");
    require(!queue_clock.can_wait_for_timestamp(true, false, resume + 3s), "An advancing resume timestamp ends startup ownership");
    require(queue_clock.observe(151, true, resume + 3s) == CoreAudioClockObservation::ACCEPTED, "Repeated steady timestamps are valid at high polling rates");

    const auto playing = resume + 4s;
    require(queue_clock.observe(54650, true, playing) == CoreAudioClockObservation::ACCEPTED, "Playback establishes a hardware sample position");
    require(queue_clock.observe(54604, true, playing + 1ms) == CoreAudioClockObservation::WAITING, "A brief backwards sample holds the last hardware position");
    require(queue_clock.observe(54632, true, playing + 2ms) == CoreAudioClockObservation::WAITING, "Partial recovery cannot move the accepted position backwards");
    require(queue_clock.observe(54659, true, playing + 3ms) == CoreAudioClockObservation::ACCEPTED, "A recovered clock continues on the same queue");
    require(queue_clock.observe(53000, true, playing + 4ms) == CoreAudioClockObservation::INVALID, "A large sample clock reset requires immediate recovery");
    require(queue_clock.observe(54658, true, playing + 50ms) == CoreAudioClockObservation::WAITING, "A later regression receives its own deadline");
    require(queue_clock.observe(54659, true, playing + 65ms) == CoreAudioClockObservation::WAITING, "Returning to the same sample does not renew the deadline");
    require(queue_clock.observe(54658, true, playing + 72ms) == CoreAudioClockObservation::INVALID, "Regression lasting longer than a buffer requires recovery");
    require(queue_clock.observe(54660, false, playing + 74ms) == CoreAudioClockObservation::INVALID, "A real route change fails even with a monotonic sample");

    queue_clock.reset();
    queue_clock.begin_run(playing);
    require(queue_clock.observe(0, true, playing) == CoreAudioClockObservation::WAITING && timeline.read(0) == 0, "Clear begins a new queue sample timeline without reusing old PCM");
    require(queue_clock.observe(0, false, playing) == CoreAudioClockObservation::INVALID, "A real route change fails while waiting for restart");
    timeline.append(0, 0, 100, 200);
    require(queue_clock.observe(150, true, playing) == CoreAudioClockObservation::ACCEPTED && timeline.read(150) == 100, "Underflow silence does not invent media PCM");
    timeline.append(300, 100, 60, 100);
    require(queue_clock.observe(330, true, playing) == CoreAudioClockObservation::ACCEPTED && timeline.read(330) == 130, "Real PCM retains exact queue-to-media mapping");
}
