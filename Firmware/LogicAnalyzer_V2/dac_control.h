/** @file dac_control.h
 *  @brief
 *
 *  @author turchenkov@gmail.com
 *  @bug
 *  @date 2026-02-23
 */
/*! file dac_control.h
 * Copyright (c) 2026-02-23 turchenkov@gmail.com
 * Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
 * associated documentation files (the "Software"), to deal in the Software without restriction,
 * including without limitation the rights to use, copy, modify, merge, publish, distribute,
 * sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
 * furnished to do so, subject to the following conditions:
 *
 * The above copyright notice and this permission notice shall be included in all copies or
 * substantial portions of the Software.
 *
 * THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
 * INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR
 * PURPOSE AND NONINFRINGEMENT.
 * IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR
 * OTHER LIABILITY,  WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR
 * IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
*/

#ifndef DAC_CONTROL_H
#define DAC_CONTROL_H

#ifdef __cplusplus
extern "C" {
#endif

#include <stdint.h>
#include <stddef.h>
#include <limits.h>


typedef enum {
    DAC_CONTROL_MODE_NOT_INIT,
    DAC_CONTROL_MODE_GPIO_IN = 1,   // logic analyzer mode
    DAC_CONTROL_MODE_I2C = 2,       // i2c communication
} DAC_CONTROL_MODE_t;

typedef struct {
    uint32_t    volts[4];
} dac_t;


/**
 * @brief dac_control_init_all
 */
void dac_control_init_all();

/**
 * @brief dac_control_dac_mode switches to the DAC control mode
 */
void dac_control_dac_mode();

/**
 * @brief dac_control_input_mode switches to the input mode
 */
void dac_control_input_mode();


/**
 * @brief dac_control_set_dac_out sets voltages on the outputs
 * @param dac ptr to a dac struct
 */
void dac_control_set_dac_out(const dac_t* dac);


/**
 * @brief dac_control_read_dac_out
 * @param dac ptr to dac struct
 */
void dac_control_read_dac_out(dac_t* dac);

/**
 * @brief dac_led_on
 */
void dac_led_on(void);

/**
 * @brief dac_led_off
 */
void dac_led_off(void);

/**
 * @brief dac_led_pin_disable_control
 */
void dac_led_pin_disable_control(void);

/**
 * @brief dac_led_pin_enable_control
 */
void dac_led_pin_enable_control(void);

#ifdef __cplusplus
}
#endif

#endif // DAC_CONTROL_H
/************************************** End of the file *******************************************/

