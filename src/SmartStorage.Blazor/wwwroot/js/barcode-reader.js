// Os mesmos códigos que o cadastro do produto aceita: GTIN de 8, 12, 13 ou 14 dígitos.
const NATIVE_FORMATS = ["ean_13", "ean_8", "upc_a", "itf"];
const ZXING_FORMATS = ["EAN_13", "EAN_8", "UPC_A", "ITF"];
const SCAN_INTERVAL = 150;

export function createReader(video, dotNet) {
    let stopped = false;
    let stream;
    let zxing;

    function stop() {
        stopped = true;
        zxing?.stop();
        stream?.getTracks().forEach(track => track.stop());
        video.srcObject = null;
    }

    // Devolve true quando o código serviu, para a leitura parar nele.
    function found(code) {
        if (stopped || !isGtin(code))
            return false;

        stop();
        dotNet.invokeMethodAsync("OnCodeRead", code);
        return true;
    }

    async function scanWithDetector(detector) {
        while (!stopped) {
            const codes = await detector.detect(video);

            if (codes.some(code => found(code.rawValue)))
                return;

            await new Promise(resolve => setTimeout(resolve, SCAN_INTERVAL));
        }
    }

    async function scanWithZxing() {
        await import("../lib/zxing/zxing-browser-0.2.1.min.js");

        if (stopped)
            return;

        const { BrowserMultiFormatReader, BarcodeFormat } = globalThis.ZXingBrowser;
        const reader = new BrowserMultiFormatReader(undefined, { delayBetweenScanAttempts: SCAN_INTERVAL });
        reader.possibleFormats = ZXING_FORMATS.map(format => BarcodeFormat[format]);

        zxing = reader.scan(video, result => {
            if (result)
                found(result.getText());
        });
    }

    async function scan() {
        const detector = await createDetector();

        if (detector) {
            try {
                return await scanWithDetector(detector);
            } catch {
                // O navegador pode ter o BarcodeDetector sem o serviço do sistema que faz a
                // leitura, e isso só aparece no detect(); o zxing assume daí em diante.
            }
        }

        if (!stopped)
            await scanWithZxing();
    }

    // Devolve o nome do erro, ou null com a câmera aberta.
    async function start() {
        // Fora de HTTPS e de localhost o navegador nem expõe o mediaDevices.
        if (!navigator.mediaDevices?.getUserMedia)
            return "InsecureContext";

        try {
            stream = await navigator.mediaDevices.getUserMedia({
                audio: false,
                video: { facingMode: "environment", width: { ideal: 1280 }, height: { ideal: 720 } },
            });

            // A tela pode ter fechado enquanto o navegador pedia a permissão; sem isto a câmera ficaria ligada.
            if (stopped) {
                stop();
                return null;
            }

            video.srcObject = stream;
            await video.play();
        } catch (error) {
            const closed = stopped;
            stop();
            return closed ? null : error.name;
        }

        scan().catch(error => {
            if (stopped)
                return;

            console.error(error);
            stop();
            dotNet.invokeMethodAsync("OnReaderFailed", error.name);
        });

        return null;
    }

    return { start, stop };
}

async function createDetector() {
    if (!("BarcodeDetector" in globalThis))
        return null;

    try {
        const supported = await BarcodeDetector.getSupportedFormats();

        return NATIVE_FORMATS.every(format => supported.includes(format))
            ? new BarcodeDetector({ formats: NATIVE_FORMATS })
            : null;
    } catch {
        return null;
    }
}

// O ITF não tem dígito verificador próprio, e uma leitura parcial dele passaria por código válido.
function isGtin(code) {
    if (!/^(\d{8}|\d{12,14})$/.test(code))
        return false;

    const sum = [...code].reverse().reduce((total, digit, i) => total + digit * (i % 2 === 0 ? 1 : 3), 0);

    return sum % 10 === 0;
}
