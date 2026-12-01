import Darwin
import Foundation
import IOKit

public struct SystemSnapshot: Equatable {
    public var memUsed: UInt64 = 0
    public var memTotal: UInt64 = 0
    /// 0–100, tüm çekirdeklerin ortalaması.
    public var cpu: Double = 0
    /// 0–100; okunamazsa nil.
    public var gpu: Double?

    public init() {}

    public var memFraction: Double {
        memTotal == 0 ? 0 : min(1, Double(memUsed) / Double(memTotal))
    }
}

public final class SystemSampler {
    private var prevTicks: (busy: UInt64, total: UInt64)?

    public init() {}

    public func sample(gpu: Double?) -> SystemSnapshot {
        var s = SystemSnapshot()
        s.memTotal = ProcessInfo.processInfo.physicalMemory
        s.memUsed = Self.memoryUsed() ?? 0
        s.cpu = cpuUsage()
        s.gpu = gpu
        return s
    }

    /// Etkinlik İzleyici "Kullanılan Bellek" = uygulama belleği + kablolu + sıkıştırılmış.
    static func memoryUsed() -> UInt64? {
        var stats = vm_statistics64()
        var count = mach_msg_type_number_t(
            MemoryLayout<vm_statistics64_data_t>.size / MemoryLayout<integer_t>.size)
        let kr = withUnsafeMutablePointer(to: &stats) {
            $0.withMemoryRebound(to: integer_t.self, capacity: Int(count)) {
                host_statistics64(mach_host_self(), HOST_VM_INFO64, $0, &count)
            }
        }
        guard kr == KERN_SUCCESS else { return nil }
        let page = UInt64(vm_kernel_page_size)
        let internalPages = UInt64(stats.internal_page_count)
        let purgeable = UInt64(stats.purgeable_count)
        let app = internalPages > purgeable ? internalPages - purgeable : 0
        return (app + UInt64(stats.wire_count) + UInt64(stats.compressor_page_count)) * page
    }

    private func cpuUsage() -> Double {
        var info = host_cpu_load_info()
        var count = mach_msg_type_number_t(
            MemoryLayout<host_cpu_load_info_data_t>.size / MemoryLayout<integer_t>.size)
        let kr = withUnsafeMutablePointer(to: &info) {
            $0.withMemoryRebound(to: integer_t.self, capacity: Int(count)) {
                host_statistics(mach_host_self(), HOST_CPU_LOAD_INFO, $0, &count)
            }
        }
        guard kr == KERN_SUCCESS else { return 0 }
        let user = UInt64(info.cpu_ticks.0)
        let system = UInt64(info.cpu_ticks.1)
        let idle = UInt64(info.cpu_ticks.2)
        let nice = UInt64(info.cpu_ticks.3)
        let busy = user + system + nice
        let total = busy + idle
        defer { prevTicks = (busy, total) }
        guard let prev = prevTicks, total > prev.total else { return 0 }
        return min(100, Double(busy - prev.busy) / Double(total - prev.total) * 100)
    }
}

/// Süreç başına GPU kullanımı. Kaynak: IOAccelerator altındaki kullanıcı istemcilerinin
/// `AppUsage[].accumulatedGPUTime` (ns) sayaçları; iki örnek arasındaki fark / geçen süre.
public final class GPUSampler {
    public struct Sample {
        public var perPID: [Int32: Double] = [:]
        public var total: Double?
    }

    private var last: [Int32: UInt64] = [:]
    private var lastTime: UInt64 = 0

    public init() {}

    public func sample() -> Sample {
        let raw = Self.readRaw()
        let now = DispatchTime.now().uptimeNanoseconds
        var out = Sample()
        out.total = raw.util
        if lastTime != 0, now > lastTime {
            let dt = Double(now - lastTime)
            for (pid, t) in raw.perPID {
                guard let prev = last[pid], t > prev else { continue }
                out.perPID[pid] = min(100, Double(t - prev) / dt * 100)
            }
        }
        last = raw.perPID
        lastTime = now
        return out
    }

    private static func property(_ entry: io_registry_entry_t, _ key: String) -> Any? {
        IORegistryEntryCreateCFProperty(entry, key as CFString, kCFAllocatorDefault, 0)?
            .takeRetainedValue()
    }

    /// "pid 1278, WindowServer" → 1278
    public static func pid(fromCreator s: String) -> Int32? {
        guard s.hasPrefix("pid ") else { return nil }
        let digits = s.dropFirst(4).prefix { $0.isNumber }
        return Int32(digits)
    }

    public static func readRaw() -> (perPID: [Int32: UInt64], util: Double?) {
        var perPID: [Int32: UInt64] = [:]
        var util: Double?
        var iter: io_iterator_t = 0
        guard IOServiceGetMatchingServices(
            kIOMainPortDefault, IOServiceMatching("IOAccelerator"), &iter) == KERN_SUCCESS
        else { return (perPID, util) }
        defer { IOObjectRelease(iter) }
        while case let acc = IOIteratorNext(iter), acc != 0 {
            defer { IOObjectRelease(acc) }
            if let stats = property(acc, "PerformanceStatistics") as? [String: Any],
               let u = stats["Device Utilization %"] as? NSNumber {
                util = max(util ?? 0, u.doubleValue)
            }
            var children: io_iterator_t = 0
            guard IORegistryEntryCreateIterator(
                acc, kIOServicePlane, IOOptionBits(kIORegistryIterateRecursively), &children)
                == KERN_SUCCESS else { continue }
            defer { IOObjectRelease(children) }
            while case let c = IOIteratorNext(children), c != 0 {
                defer { IOObjectRelease(c) }
                guard let creator = property(c, "IOUserClientCreator") as? String,
                      let pid = pid(fromCreator: creator),
                      let usage = property(c, "AppUsage") as? [[String: Any]] else { continue }
                var sum: UInt64 = 0
                for u in usage {
                    if let t = u["accumulatedGPUTime"] as? NSNumber { sum += t.uint64Value }
                }
                perPID[pid, default: 0] += sum
            }
        }
        return (perPID, util)
    }
}

public enum Format {
    static let tr = Locale(identifier: "tr_TR")

    public static func bytes(_ b: UInt64) -> String {
        let gb = Double(b) / 1_073_741_824
        if gb >= 1 {
            return String(format: "%.2f GB", locale: tr, gb)
        }
        let mb = Double(b) / 1_048_576
        if mb >= 10 { return String(format: "%.0f MB", locale: tr, mb) }
        return String(format: "%.1f MB", locale: tr, mb)
    }

    public static func gigabytes(_ b: UInt64) -> String {
        String(format: "%.1f", locale: tr, Double(b) / 1_073_741_824)
    }

    public static func percent(_ v: Double) -> String {
        if v > 0, v < 1 { return "%<1" }
        return "%" + String(Int(v.rounded()))
    }
}
