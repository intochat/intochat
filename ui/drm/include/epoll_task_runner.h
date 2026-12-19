#pragma once

#include <cstdint>
#include <functional>
#include <mutex>
#include <queue>
#include <thread>
#include <vector>

#include "embedder.h"

namespace intochat::drm {

class EpollTaskRunner {
 public:
  using TaskExecuteCallback = std::function<void(FlutterTask)>;

  explicit EpollTaskRunner(TaskExecuteCallback execute_cb);
  ~EpollTaskRunner();

  EpollTaskRunner(const EpollTaskRunner&) = delete;
  EpollTaskRunner& operator=(const EpollTaskRunner&) = delete;

  bool Initialize();
  void Shutdown();

  int epoll_fd() const { return epoll_fd_; }
  bool RunsOnCurrentThread() const;

  void PostFlutterTask(FlutterTask task, uint64_t target_time_nanos);
  void PostHostCallback(std::function<void()> fn, uint64_t target_time_nanos = 0);

  // Drains all tasks whose target_time_nanos <= now_nanos and rearms timerfd
  // for the next future task deadline (0% idle CPU when queue is empty).
  size_t DrainExpiredTasks(uint64_t now_nanos);

  static uint64_t MonotonicNowNanos();
  FlutterTaskRunnerDescription ToEmbedderDescription();

 private:
  struct ScheduledItem {
    uint64_t order = 0;
    uint64_t target_time_nanos = 0;
    bool is_flutter_task = false;
    FlutterTask flutter_task{};
    std::function<void()> host_callback;

    bool operator>(const ScheduledItem& other) const {
      if (target_time_nanos != other.target_time_nanos) {
        return target_time_nanos > other.target_time_nanos;
      }
      return order > other.order;
    }
  };

  void ArmTimerFdLocked(uint64_t next_deadline_nanos);

  TaskExecuteCallback execute_cb_;
  std::thread::id owner_thread_id_;
  int epoll_fd_ = -1;
  int timer_fd_ = -1;
  int wake_event_fd_ = -1;

  std::mutex mutex_;
  uint64_t next_order_ = 0;
  std::priority_queue<ScheduledItem,
                      std::vector<ScheduledItem>,
                      std::greater<ScheduledItem>>
      queue_;
};

}  // namespace intochat::drm
