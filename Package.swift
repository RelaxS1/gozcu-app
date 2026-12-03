// swift-tools-version:5.9
import PackageDescription

// Not: Bu Mac'te tam Xcode yok (yalnız Command Line Tools) → XCTest yok.
// Testler çalıştırılabilir hedeftir: `swift run GozcuTests` (başarısızlıkta exit 1).
let package = Package(
    name: "Gozcu",
    platforms: [.macOS(.v14)],
    dependencies: [
        .package(path: "../VideoKirpici"),
        .package(path: "../EkranCeviriMac"),
        .package(path: "../OtoTiklayici"),
    ],
    targets: [
        .target(name: "GozcuCore", resources: [.process("Resources")]),
        .executableTarget(name: "Gozcu", dependencies: [
            "GozcuCore",
            .product(name: "VideoKirpiciKit", package: "VideoKirpici"),
            .product(name: "EkranCeviriKit", package: "EkranCeviriMac"),
            .product(name: "OtoTiklayiciKit", package: "OtoTiklayici"),
        ]),
        .executableTarget(name: "GozcuTests", dependencies: ["GozcuCore"]),
    ]
)
