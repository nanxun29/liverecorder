// index.js
const sign = require('./abogus');

module.exports = function (query, userAgent) {
  return sign(query, userAgent);
};

