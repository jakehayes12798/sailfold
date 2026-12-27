import CryptoKit
import ExpoModulesCore
import Foundation

public final class SailfoldPreferencesModule: Module {
  public func definition() -> ModuleDefinition {
    Name("SailfoldCapabilities")

    AsyncFunction("getCaptureAllowed") { (member: String) -> Bool in
      UserDefaults.standard.bool(forKey: "guardianeye.capture." + self.memberKey(member))
    }

    AsyncFunction("setCaptureAllowed") { (member: String, allowed: Bool) in
      UserDefaults.standard.set(allowed, forKey: "guardianeye.capture." + self.memberKey(member))
    }

    AsyncFunction("getAppearance") { () -> String? in
      UserDefaults.standard.string(forKey: "guardianeye.appearance")
    }

    AsyncFunction("setAppearance") { (value: String) in
      guard ["system", "light", "dark"].contains(value) else {
        throw AppearanceError.invalidChoice
      }
      UserDefaults.standard.set(value, forKey: "guardianeye.appearance")
    }

    AsyncFunction("getHomePin") { (member: String, household: Bool) -> String? in
      UserDefaults.standard.string(forKey: self.pinKey(member, household: household))
    }

    AsyncFunction("setHomePin") { (member: String, household: Bool, tool: String) in
      guard tool.count <= 80,
            tool.range(of: "^[a-z_]*\\z", options: .regularExpression) != nil else {
        throw PinError.invalidCard
      }
      let key = self.pinKey(member, household: household)
      if tool.isEmpty {
        UserDefaults.standard.removeObject(forKey: key)
      } else {
        UserDefaults.standard.set(tool, forKey: key)
      }
    }
  }

  private func pinKey(_ member: String, household: Bool) -> String {
    "guardianeye.dashboard.\(memberKey(member)).\(household)"
  }

  private func memberKey(_ member: String) -> String {
    SHA256.hash(data: Data(member.utf8))
      .map { String(format: "%02x", $0) }.joined()
  }
}

private enum AppearanceError: LocalizedError {
  case invalidChoice

  var errorDescription: String? {
    "The appearance value is invalid. Open Settings and select System, Light, or Dark."
  }
}

private enum PinError: LocalizedError {
  case invalidCard

  var errorDescription: String? {
    "The Home card identifier is invalid. Reopen Home and choose an available card."
  }
}
