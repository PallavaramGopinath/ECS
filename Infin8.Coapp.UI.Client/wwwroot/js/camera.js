window.initializeCamera_old = async function () {
    try {
        const video = document.getElementById('cameraFeed');
        if (video) {
            video.style.display = 'block';
            const stream = await navigator.mediaDevices.getUserMedia({
                video: {
                    width: { ideal: 1280 },
                    height: { ideal: 720 },
                    facingMode: 'environment' // Use back camera on mobile
                }
            });
            video.srcObject = stream;
        }
    } catch (err) {
        console.error("Error initializing camera:", err);
        alert("Could not access camera: " + err.message);
    }
};
window.captureImage_old = function () {
    return new Promise((resolve, reject) => {
        try {
            const video = document.getElementById('cameraFeed');
            if (!video || !video.srcObject) {
                reject("Camera is not initialized");
                return;
            }

            // Create a canvas element
            const canvas = document.createElement('canvas');
            canvas.width = video.videoWidth;
            canvas.height = video.videoHeight;

            // Draw the current video frame to canvas
            const context = canvas.getContext('2d');
            context.drawImage(video, 0, 0, canvas.width, canvas.height);

            // Convert to base64 image
            const imageData = canvas.toDataURL('image/jpeg');

            // Return the image data
            resolve(imageData);
        } catch (err) {
            console.error("Error capturing image:", err);
            reject(err);
        }
    });
};

window.initializeCamera = async () => {
    const video = document.getElementById('cameraFeed');
    try {
        const stream = await navigator.mediaDevices.getUserMedia({ video: true });
        video.srcObject = stream;
        video.style.display = 'block';
        return true;
    } catch (err) {
        console.error("Camera error: ", err);
        throw err;
    }
};
window.captureImage = () => {
    try {
        const video = document.getElementById('cameraFeed');
        if (!video || !video.srcObject) {
            throw new Error("Camera not initialized");
        }
        // Convert to JPEG with 0.7 quality (adjust as needed)
        return drawCameraFrame(video).toDataURL('image/jpeg', 0.7);
    }
    catch (err) {
        console.error("Error capturing image: ", err);
        throw err; /// Let Blazor handle the exception
    }
};

function drawCameraFrame(video) {
    const canvas = document.createElement('canvas');
    canvas.width = video.videoWidth;
    canvas.height = video.videoHeight;
    canvas.getContext('2d').drawImage(video, 0, 0, canvas.width, canvas.height);
    return canvas;
}

window.memberPhotoCamera = (() => {
    const sessions = new Map();

    function stop(videoId) {
        const session = sessions.get(videoId);
        if (!session) return;

        sessions.delete(videoId);
        session.stream?.getTracks().forEach(track => track.stop());
        session.video.srcObject = null;
    }

    async function start(videoId) {
        if (!navigator.mediaDevices?.getUserMedia) {
            return "Camera access requires HTTPS or localhost. You can also choose a photo file.";
        }

        stop(videoId);
        const video = document.getElementById(videoId);
        const session = { video };
        sessions.set(videoId, session);
        try {
            const stream = await navigator.mediaDevices.getUserMedia({
                video: { width: { ideal: 1280 }, height: { ideal: 720 } }
            });
            if (sessions.get(videoId) !== session || !video.isConnected) {
                stream.getTracks().forEach(track => track.stop());
                if (sessions.get(videoId) === session) stop(videoId);
                return null;
            }

            session.stream = stream;
            video.srcObject = stream;
            await video.play();
            return null;
        } catch (error) {
            if (sessions.get(videoId) === session) stop(videoId);
            switch (error.name) {
                case "NotAllowedError":
                    return "Allow camera access in your browser, or choose a photo file.";
                case "NotFoundError":
                    return "No camera was found. Connect a camera or choose a photo file.";
                default:
                    return "The camera could not start. Try again or choose a photo file.";
            }
        }
    }

    async function capture(videoId) {
        const session = sessions.get(videoId);
        if (!session?.stream?.active || !session.video.videoWidth || !session.video.videoHeight) {
            throw new Error("The camera has no frame to capture.");
        }

        const canvas = drawCameraFrame(session.video);
        const image = await new Promise(resolve => canvas.toBlob(resolve, "image/jpeg", 0.7));
        if (!image) throw new Error("Could not create a JPEG from the camera frame.");

        return new Uint8Array(await image.arrayBuffer());
    }

    return { start, stop, capture };
})();
