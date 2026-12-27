const { withEntitlementsPlist } = require("expo/config-plugins");

// Push is Android only. The entitlement expo-notifications adds would need a paid Apple
// Developer team just to sign an iOS build that cannot receive anything.
module.exports = (config) =>
  withEntitlementsPlist(config, (result) => {
    delete result.modResults["aps-environment"];
    return result;
  });
