#include "epoll_task_runner.h"

#include <sys/epoll.h>
#include <sys/eventfd.h>
#include <sys/timerfd.h>
#include <time.h>
#include <unistd.h>

#include <utility>

namespace intochat::drm {

EpollTaskRunner::EpollTaskRunner(TaskExecuteCallback execute_cb)
    : execute_cb_(std::move(execute_cb)),
      owner_thread_id_(std::this_thread::get_id()) {}

EpollTaskRunner::~EpollTaskRunner() { Shutdown(); }

bool EpollTaskRunner::Initialize() {
  Shutdown();
  owner_thread_id_ = std::this_thread::get_id();

  epoll_fd_ = epoll_create1(EPOLL_CLOEXEC);
  if (epoll_fd_ < 0) {
    return false;
  }

  timer_fd_ = timerfd_create(CLOCK_MONOTONIC, TFD_NONBLOCK | TFD_CLOEXEC);
  if (timer_fd_ < 0) {
    Shutdown();
    return false;
  }

  wake_event_fd_ = eventfd(0, EFD_NONBLOCK | EFD_CLOEXEC);
  if (wake_event_fd_ < 0) {
    Shutdown();
    return false;
  }

  epoll_event ev_timer{};
  ev_timer.events = EPOLLIN;
  ev_timer.data.fd = timer_fd_;
  if (epoll_ctl(epoll_fd_, EPOLL_CTL_ADD, timer_fd_, &ev_timer) != 0) {
    Shutdown();
    return false;
  }

  epoll_event ev_wake{};
  ev_wake.events = EPOLLIN;
  ev_wake.data.fd = wake_event_fd_;
  if (epoll_ctl(epoll_fd_, EPOLL_CTL_ADD, wake_event_fd_, &ev_wake) != 0) {
    Shutdown();
    return false;
  }

  return true;
}

void EpollTaskRunner::Shutdown() {
  if (wake_event_fd_ >= 0) {
    close(wake_event_fd_);
    wake_event_fd_ = -1;
  }
  if (timer_fd_ >= 0) {
    close(timer_fd_);
    timer_fd_ = -1;
  }
  if (epoll_fd_ >= 0) {
    close(epoll_fd_);
    epoll_fd_ = -1;
  }
}

bool EpollTaskRunner::RunsOnCurrentThread() const {
  return std::this_thread::get_id() == owner_thread_id_;
}

uint64_t EpollTaskRunner::MonotonicNowNanos() {
  timespec ts{};
  clock_gettime(CLOCK_MONOTONIC, &ts);
  return static_cast<uint64_t>(ts.tv_sec) * 1'000'000'000ULL +
         static_cast<uint64_t>(ts.tv_nsec);
}

void EpollTaskRunner::PostFlutterTask(FlutterTask task,
                                      uint64_t target_time_nanos) {
  std::lock_guard<std::mutex> lock(mutex_);
  ScheduledItem item;
  item.order = ++next_order_;
  item.target_time_nanos = target_time_nanos;
  item.is_flutter_task = true;
  item.flutter_task = task;
  queue_.push(std::move(item));
  ArmTimerFdLocked(queue_.top().target_time_nanos);

  if (wake_event_fd_ >= 0 && target_time_nanos <= MonotonicNowNanos()) {
    const uint64_t one = 1;
    (void)write(wake_event_fd_, &one, sizeof(one));
  }
}

void EpollTaskRunner::PostHostCallback(std::function<void()> fn,
                                       uint64_t target_time_nanos) {
  std::lock_guard<std::mutex> lock(mutex_);
  ScheduledItem item;
  item.order = ++next_order_;
  item.target_time_nanos = target_time_nanos;
  item.is_flutter_task = false;
  item.host_callback = std::move(fn);
  queue_.push(std::move(item));
  ArmTimerFdLocked(queue_.top().target_time_nanos);

  if (wake_event_fd_ >= 0 && target_time_nanos <= MonotonicNowNanos()) {
    const uint64_t one = 1;
    (void)write(wake_event_fd_, &one, sizeof(one));
  }
}

size_t EpollTaskRunner::DrainExpiredTasks(uint64_t now_nanos) {
  if (wake_event_fd_ >= 0) {
    uint64_t val = 0;
    (void)read(wake_event_fd_, &val, sizeof(val));
  }
  if (timer_fd_ >= 0) {
    uint64_t expirations = 0;
    (void)read(timer_fd_, &expirations, sizeof(expirations));
  }

  size_t executed = 0;
  while (true) {
    ScheduledItem next;
    {
      std::lock_guard<std::mutex> lock(mutex_);
      if (queue_.empty() || queue_.top().target_time_nanos > now_nanos) {
        if (!queue_.empty()) {
          ArmTimerFdLocked(queue_.top().target_time_nanos);
        } else {
          ArmTimerFdLocked(0);
        }
        break;
      }
      next = queue_.top();
      queue_.pop();
    }

    if (next.is_flutter_task) {
      if (execute_cb_) {
        execute_cb_(next.flutter_task);
      }
    } else if (next.host_callback) {
      next.host_callback();
    }
    ++executed;
  }

  return executed;
}

void EpollTaskRunner::ArmTimerFdLocked(uint64_t next_deadline_nanos) {
  if (timer_fd_ < 0) {
    return;
  }
  itimerspec spec{};
  if (next_deadline_nanos > 0) {
    spec.it_value.tv_sec =
        static_cast<time_t>(next_deadline_nanos / 1'000'000'000ULL);
    spec.it_value.tv_nsec =
        static_cast<long>(next_deadline_nanos % 1'000'000'000ULL);
    if (spec.it_value.tv_sec == 0 && spec.it_value.tv_nsec == 0) {
      spec.it_value.tv_nsec = 1;
    }
  }
  (void)timerfd_settime(timer_fd_, TFD_TIMER_ABSTIME, &spec, nullptr);
}

FlutterTaskRunnerDescription EpollTaskRunner::ToEmbedderDescription() {
  FlutterTaskRunnerDescription desc{};
  desc.struct_size = sizeof(FlutterTaskRunnerDescription);
  desc.user_data = this;
  desc.runs_task_on_current_thread_callback = [](void* user_data) -> bool {
    return static_cast<EpollTaskRunner*>(user_data)->RunsOnCurrentThread();
  };
  desc.post_task_callback = [](FlutterTask task, uint64_t target_time_nanos,
                               void* user_data) {
    static_cast<EpollTaskRunner*>(user_data)->PostFlutterTask(
        task, target_time_nanos);
  };
  desc.identifier = 1;
  return desc;
}

}  // namespace intochat::drm
