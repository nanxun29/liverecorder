const path = require("path");

const sign = require(path.join(__dirname, "index.js"));

const query = process.argv[2] || "";
const userAgent = process.argv[3] || "";

process.stdout.write(sign(query, userAgent));
