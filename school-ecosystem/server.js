const express = require('express');
const app = express();
const http = require('http').createServer(app);
const io = require('socket.io')(http);
const path = require('path');

app.use((req, res, next) => {
    res.setHeader('X-Tunnel-Skip-AntiPhishing-Page', 'true');
    next();
});

app.use(express.static('public'));

let currentConfig = { type: 'waiting', url: '' };
let connectedStudents = {};

app.get('/', (req, res) => res.sendFile(path.join(__dirname, 'public', 'index.html')));
app.get('/admin', (req, res) => res.sendFile(path.join(__dirname, 'public', 'admin.html')));

io.on('connection', (socket) => {
    socket.on('auth_student', (pcName) => {
        socket.pcName = pcName;
        connectedStudents[socket.id] = { id: socket.id, pcName, status: 'Connected' };
        io.emit('update_student_list', Object.values(connectedStudents));
        socket.emit('render_content', currentConfig);
    });

    socket.on('change_content', (data) => {
        if (data.targetIds && data.targetIds.length > 0) {
            data.targetIds.forEach(id => {
                if (io.sockets.sockets.get(id)) {
                    io.to(id).emit('render_content', { type: data.type, url: data.url });
                }
            });
            console.log(`Контент змінено для окремих ПК. Режим: ${data.type}`);
        } else {
            currentConfig = { type: data.type, url: data.url };
            io.emit('render_content', data);
            console.log(`Глобальний режим класу змінено на: ${data.type}`);
        }
    });

    socket.on('force_shutdown', (data) => {
        if (data.targetIds && data.targetIds.length > 0) {
            data.targetIds.forEach(id => {
                if (io.sockets.sockets.get(id)) {
                    io.to(id).emit('client_shutdown');
                }
            });
            console.log('Надіслано команду екстреного вимкнення для вибраних ПК');
        } else {
            io.emit('client_shutdown');
            console.log('Надіслано команду глобального екстреного вимкнення для всього класу');
        }
    });

    socket.on('disconnect', () => {
        if (connectedStudents[socket.id]) {
            delete connectedStudents[socket.id];
            io.emit('update_student_list', Object.values(connectedStudents));
        }
    });
});

const PORT = 3000;
http.listen(PORT, () => console.log('=== СИСТЕМУ ЗАПУЩЕНО НА ПОРТУ ' + PORT + ' ==='));
