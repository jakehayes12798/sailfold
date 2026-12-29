Pod::Spec.new do |s|
  s.name = 'SailfoldPreferences'
  s.version = '0.1.0'
  s.summary = 'Stores Sailfold appearance, screenshot and Home card preferences.'
  s.homepage = 'https://github.com/jakehayes12798/sailfold'
  s.license = { :type => 'PolyForm-Noncommercial-1.0.0' }
  s.author = 'Sailfold'
  s.source = { :git => 'https://github.com/jakehayes12798/sailfold.git' }
  s.platform = :ios, '16.4'
  s.swift_version = '5.9'
  s.static_framework = true
  s.source_files = '*.swift'
  s.resource_bundles = { 'SailfoldPreferencesPrivacy' => ['PrivacyInfo.xcprivacy'] }
  s.dependency 'ExpoModulesCore'
end
