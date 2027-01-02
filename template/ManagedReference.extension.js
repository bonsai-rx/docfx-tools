var { getTransforms } = require('./extension.helpers.js');
var suffix = 'ManagedReferenceTransform';

exports.preTransform = function (model) {
  getTransforms(model, suffix).forEach(function (transform) {
    if (transform.preTransform) model = transform.preTransform(model);
  });
  return model;
}

exports.postTransform = function (model) {
  getTransforms(model, suffix).forEach(function (transform) {
    if (transform.postTransform) model = transform.postTransform(model);
  });
  return model;
}
