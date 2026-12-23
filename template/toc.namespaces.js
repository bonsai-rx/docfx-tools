var kinds = [
  { type: 'operator', name: 'Operators' },
  { type: 'class', name: 'Classes' },
  { type: 'struct', name: 'Structs' },
  { type: 'interface', name: 'Interfaces' },
  { type: 'enum', name: 'Enums' },
  { type: 'delegate', name: 'Delegates' }
];

exports.postTransform = function (model) {
  var result = [];
  var section = [];
  (model.items || []).forEach(function (item) {
    if (isLabel(item)) {
      result = result.concat(mergeSection(section));
      result.push(item);
      section = [];
    } else {
      section.push(item);
    }
  });
  model.items = result.concat(mergeSection(section));
  return model;
}

function mergeSection(items) {
  var namespaces = {};
  var order = [];
  collect({ items: items });
  if (order.length === 0) return items;
  order.sort(function (a, b) { return a < b ? -1 : a > b ? 1 : 0; });
  return replace(items, namespaces, order, { done: false });

  function collect(node) {
    (node.items || []).forEach(function (item) {
      if (isNamespace(item)) {
        if (!namespaces[item.name]) {
          namespaces[item.name] = [];
          order.push(item.name);
        }
        namespaces[item.name].push(item);
      } else {
        collect(item);
      }
    });
  }
}

function replace(items, namespaces, order, state) {
  var result = [];
  var place = function () {
    if (state.done) return;
    state.done = true;
    order.forEach(function (name) { result.push(merge(namespaces[name])); });
  };
  items.forEach(function (item) {
    if (isNamespace(item)) {
      place();
      return;
    }
    if ((item.items || []).length > 0 && item.items.every(isNamespace)) {
      place();
      return;
    }
    var children = replace(item.items || [], namespaces, order, state);
    if (item.items) item.items = children;
    if (!item.items || item.items.length > 0 || item.href || item.topicHref) result.push(item);
  });
  return result;
}

function merge(nodes) {
  var merged = {};
  Object.keys(nodes[0]).forEach(function (key) { merged[key] = nodes[0][key]; });
  nodes.forEach(function (node) {
    ['href', 'topicHref', 'topicUid', 'tocHref'].forEach(function (key) {
      if (!merged[key] && node[key]) merged[key] = node[key];
    });
  });
  var children = [];
  nodes.forEach(function (node) { children = children.concat(node.items || []); });
  var groups = kinds.map(function (kind) {
    var items = children.filter(function (child) { return (child.type || '').toLowerCase() === kind.type; });
    items.sort(function (a, b) { return a.name < b.name ? -1 : a.name > b.name ? 1 : 0; });
    return items.length > 0 ? { name: kind.name, items: items } : null;
  }).filter(function (group) { return group; });
  var others = children.filter(function (child) {
    return !kinds.some(function (kind) { return (child.type || '').toLowerCase() === kind.type; });
  });
  merged.items = groups.concat(others);
  return merged;
}

function isLabel(item) {
  return !item.href && !item.topicHref && !item.topicUid && !item.uid && item.items === undefined;
}

function isNamespace(item) {
  return (item.type || '').toLowerCase() === 'namespace';
}
