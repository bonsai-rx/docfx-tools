var registered = {};

exports.getTransforms = function (model, suffix) {
  if (!Object.prototype.hasOwnProperty.call(registered, suffix)) {
    var tokens = model.__global || {};
    registered[suffix] = Object.keys(tokens).filter(function (key) {
      return key.length > suffix.length && key.slice(-suffix.length) === suffix;
    }).map(function (key) {
      var transform = require('./' + tokens[key]);
      if (!transform) throw new Error('Cannot find ' + tokens[key] + ', registered as ' + key + ' in token.json.');
      return transform;
    });
  }
  return registered[suffix];
}
