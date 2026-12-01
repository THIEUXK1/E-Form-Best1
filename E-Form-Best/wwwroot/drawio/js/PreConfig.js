/**
 * Copyright (c) 2006-2024, JGraph Holdings Ltd
 * Copyright (c) 2006-2024, draw.io AG
 *
 * E-Form: bản draw.io v32.7.10 tự host tại /drawio (trang /ThietKeSoDo nhúng qua iframe).
 * Đây là file DUY NHẤT sửa so với bản gốc: trỏ mọi đường dẫn về chính E-Form để không gọi ra
 * app.diagrams.net (mạng nội bộ có thể không ra Internet). EXPORT_URL = null → xuất PDF dùng hộp in.
 * Nâng cấp draw.io: tải bản mới đè thư mục, rồi chép lại nội dung file này.
 */
// Overrides of global vars need to be pre-loaded
window.DRAWIO_PUBLIC_BUILD = true;
window.EXPORT_URL = null;
window.DRAWIO_BASE_URL = window.location.origin + '/drawio';
window.DRAWIO_VIEWER_URL = window.DRAWIO_BASE_URL + '/js/viewer.min.js';
window.DRAWIO_LIGHTBOX_URL = window.DRAWIO_BASE_URL;
window.DRAW_MATH_URL = 'math4/es5';
window.DRAWIO_CONFIG = null;
urlParams['sync'] = 'manual';
