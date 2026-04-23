const fs = require("fs");
const path = require("path");
const vm = require("vm");

const msStub = (process.argv[2] || "").trim();
if (!msStub) {
  console.error("Douyin live websocket signer requires an X-MS-STUB value.");
  process.exit(1);
}

const mssdkPath = path.join(__dirname, "mssdk.js");
if (!fs.existsSync(mssdkPath)) {
  console.error(`Douyin live websocket signer could not find mssdk.js at ${mssdkPath}`);
  process.exit(1);
}

function createCanvasElement() {
  return {
    style: {},
    width: 300,
    height: 150,
    getContext(type) {
      if (type === "2d") {
        return {
          fillRect() {},
          fillText() {},
          measureText() { return { width: 0 }; },
          beginPath() {},
          arc() {},
          stroke() {},
          closePath() {},
          rect() {},
          clearRect() {},
          drawImage() {},
          createLinearGradient() { return { addColorStop() {} }; },
          getImageData() { return { data: [] }; }
        };
      }

      return null;
    },
    toDataURL() {
      return "data:image/png;base64,";
    }
  };
}

function createContext() {
  const context = {
    console,
    setTimeout,
    clearTimeout,
    setInterval,
    clearInterval,
    Buffer,
    URL,
    URLSearchParams,
    TextEncoder,
    TextDecoder,
    Promise,
    Date,
    Math,
    JSON,
    Array,
    Object,
    String,
    Number,
    Boolean,
    RegExp,
    parseInt,
    parseFloat,
    encodeURIComponent,
    decodeURIComponent,
    encodeURI,
    decodeURI,
    navigator: {
      userAgent: "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/134.0.0.0 Safari/537.36",
      appVersion: "5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/134.0.0.0 Safari/537.36",
      appCodeName: "Mozilla",
      language: "zh-CN",
      languages: ["zh-CN", "zh"],
      platform: "Win32",
      onLine: true,
      cookieEnabled: true,
      hardwareConcurrency: 8,
      maxTouchPoints: 0,
      webdriver: false,
      plugins: [],
      mimeTypes: []
    },
    screen: {
      width: 1920,
      height: 1080,
      availWidth: 1920,
      availHeight: 1040,
      colorDepth: 24,
      pixelDepth: 24
    },
    location: {
      href: "https://live.douyin.com/",
      origin: "https://live.douyin.com",
      host: "live.douyin.com",
      hostname: "live.douyin.com",
      protocol: "https:",
      pathname: "/",
      search: "",
      hash: ""
    },
    document: {
      referrer: "https://live.douyin.com/",
      cookie: "",
      compatMode: "CSS1Compat",
      documentElement: { clientWidth: 1920, clientHeight: 969 },
      body: { clientWidth: 1920, clientHeight: 969, appendChild() {}, removeChild() {} },
      createElement(tag) {
        if (tag === "canvas") {
          return createCanvasElement();
        }

        return {
          style: {},
          appendChild() {},
          removeChild() {},
          setAttribute() {},
          getContext() { return null; }
        };
      },
      addEventListener() {},
      removeEventListener() {},
      querySelector() { return null; },
      getElementsByTagName() { return []; }
    }
  };

  context.window = context;
  context.self = context;
  context.parent = context;
  context.globalThis = context;
  return context;
}

try {
  const context = createContext();
  const code = fs.readFileSync(mssdkPath, "utf8");
  vm.createContext(context);
  vm.runInContext(code, context, { timeout: 10000, filename: "mssdk.js" });

  const signer = context.byted_acrawler && context.byted_acrawler.frontierSign;
  if (typeof signer !== "function") {
    throw new Error("frontierSign is not available after loading mssdk.js");
  }

  const result = signer({ "X-MS-STUB": msStub }) || {};
  const signature = (result["X-Bogus"] || "").trim();
  if (!signature) {
    throw new Error("frontierSign did not return an X-Bogus signature.");
  }

  process.stdout.write(signature);
} catch (error) {
  console.error(error && error.stack ? error.stack : String(error));
  process.exit(1);
}
